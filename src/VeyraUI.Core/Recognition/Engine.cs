using VeyraUI.Core.Text;

namespace VeyraUI.Core.Recognition;

public enum EntryKind { Unknown, Program, Game, Launcher, WebApp }
public enum ConfidenceLevel { High, Medium, Low }

/// <summary>One reason behind a classification. Code is stable (for localisation), Detail is a human-readable hint.</summary>
public sealed record EvidenceItem(string Code, string Detail, double Weight);

public sealed record Classification(
    EntryKind Kind,
    string? AppId, string? AppName,
    string? PublisherId, string? PublisherName,
    string? PlatformId, string? PlatformName,
    string? CategoryId, string? CategoryName,
    double Score, ConfidenceLevel Level,
    IReadOnlyList<EvidenceItem> Evidence,
    long? UserRuleId = null, long? UserFolderId = null)
{
    /// <summary>Low confidence: goes to the "unknown" queue, never auto-placed.</summary>
    public bool IsUnknown => Level == ConfidenceLevel.Low;
}

public sealed record ResolvedUserRule(
    long Id, string Name, IReadOnlyList<Condition> Conditions,
    string? AppName, string? PublisherName, string? PlatformName, string? CategoryName, EntryKind? Kind, long? FolderId);

/// <summary>
/// Combines independent pieces of evidence (rules, launcher records, installed-program records, EXE metadata)
/// into one classification with a confidence score. Evidence adds up as 1 - Π(1 - weight); conflicts subtract.
/// </summary>
public sealed class RecognitionEngine
{
    public const double HighThreshold = 0.85, MediumThreshold = 0.60, MinCandidate = 0.50;

    private readonly RulePack _pack;
    private readonly IReadOnlyList<ResolvedUserRule> _user;
    private readonly string _lang;
    private readonly Dictionary<string, PackPublisher> _pubByAlias = new();
    private readonly Dictionary<string, PackPlatform> _platByKey = new();
    private readonly Dictionary<string, PackPublisher> _pubById;
    private readonly Dictionary<string, PackPlatform> _platById;
    private readonly Dictionary<string, PackCategory> _catById;
    private readonly Dictionary<string, PackApp> _appById;

    public RecognitionEngine(RulePack pack, IEnumerable<ResolvedUserRule>? userRules = null, string lang = "en")
    {
        _pack = pack; _lang = lang;
        _user = (userRules ?? []).OrderByDescending(r => r.Conditions.Count).ThenByDescending(r => r.Id).ToList();
        _pubById = pack.Publishers.ToDictionary(p => p.Id);
        _platById = pack.Platforms.ToDictionary(p => p.Id);
        _catById = pack.Categories.ToDictionary(c => c.Id);
        _appById = pack.Apps.ToDictionary(a => a.Id);
        foreach (var p in pack.Publishers)
            foreach (var a in p.Aliases.Append(p.Name)) _pubByAlias.TryAdd(RulePackLoader.NormalizeCompany(a), p);
        foreach (var p in pack.Platforms) _platByKey.TryAdd(Names.Key(p.Name), p);
    }

    private static double NoisyOr(IEnumerable<EvidenceItem> e) => 1 - e.Aggregate(1.0, (acc, x) => acc * (1 - x.Weight));

    public Classification Classify(ShortcutFacts f)
    {
        foreach (var r in _user)
            if (r.Conditions.Count > 0 && r.Conditions.All(c => ConditionMatcher.Matches(c, f))) return FromUser(r);

        var appSig = new Dictionary<string, List<EvidenceItem>>();
        var platSig = new Dictionary<string, List<EvidenceItem>>();
        var pubSig = new Dictionary<string, List<EvidenceItem>>();
        var adHocNames = new Dictionary<string, string>();   // ids of entities that are not in the pack (e.g. a platform only the launcher knows)
        var game = false;
        string? dynamicGameName = null;

        static void Add(Dictionary<string, List<EvidenceItem>> d, string id, EvidenceItem e)
        {
            if (!d.TryGetValue(id, out var l)) d[id] = l = new();
            l.Add(e);
        }

        foreach (var app in _pack.Apps)
            foreach (var rule in app.Rules)
                if (ConditionMatcher.Matches(rule, f)) Add(appSig, app.Id, new("rule", ConditionMatcher.Describe(rule), rule.Weight));

        foreach (var plat in _pack.Platforms)
        {
            foreach (var rule in plat.Rules)
                if (ConditionMatcher.Matches(rule, f)) Add(platSig, plat.Id, new("rule", ConditionMatcher.Describe(rule), rule.Weight));
            foreach (var rule in plat.GameRules)
                if (ConditionMatcher.Matches(rule, f)) { Add(platSig, plat.Id, new("game-rule", ConditionMatcher.Describe(rule), rule.Weight)); game = true; }
        }

        if (f.Launcher is { } lm)
        {
            var plat = _platByKey.GetValueOrDefault(Names.Key(lm.Game.Platform));
            var id = plat?.Id ?? "x:" + Names.Key(lm.Game.Platform);
            if (plat == null) adHocNames[id] = lm.Game.Platform;
            Add(platSig, id, new("launcher", lm.Evidence, lm.Confidence));
            game = true;
            dynamicGameName = lm.Game.Name;
        }

        void Publisher(string? text, string code, double weight)
        {
            var key = RulePackLoader.NormalizeCompany(text);
            if (key.Length > 0 && _pubByAlias.TryGetValue(key, out var pub)) Add(pubSig, pub.Id, new(code, text!, weight));
        }
        Publisher(f.Exe?.Company, "company", 0.60);
        Publisher(f.Exe?.Signer, "signer", f.Exe?.SignatureValid switch { true => 0.80, false => 0.15, null => 0.50 });
        Publisher(f.Installed?.App.Publisher, "installed-app", 0.70);

        // A weakly-matched app gets support when its publisher is independently confirmed (company / signer / installed record).
        var directPub = pubSig.ToDictionary(kv => kv.Key, kv => NoisyOr(kv.Value));
        foreach (var id in appSig.Keys.ToList())
        {
            var pid = _appById[id].PublisherId;
            if (pid != null && directPub.TryGetValue(pid, out var ps) && ps >= MinCandidate)
                Add(appSig, id, new("publisher-agrees", _pubById[pid].Name, Math.Round(ps * 0.4, 3)));
        }

        // --- choose the app ---
        PackApp? app0 = null; double appScore = 0;
        var ranked = appSig.Select(kv => (Id: kv.Key, Score: NoisyOr(kv.Value))).OrderByDescending(x => x.Score).ToList();
        if (ranked.Count > 0 && ranked[0].Score >= MinCandidate)
        {
            app0 = _appById[ranked[0].Id]; appScore = ranked[0].Score;
            if (ranked.Count > 1 && ranked[1].Score >= MinCandidate && appScore - ranked[1].Score < 0.15)
            {
                appScore = Math.Max(0, appScore - 0.20);
                Add(appSig, app0.Id, new("conflict", $"also looks like {_appById[ranked[1].Id].Name}", -0.0));
            }
        }

        // --- implied evidence from the chosen app ---
        if (app0 != null)
        {
            if (app0.PlatformId != null) Add(platSig, app0.PlatformId, new("implied", app0.Name, appScore * 0.9));
            if (app0.PublisherId != null) Add(pubSig, app0.PublisherId, new("implied", app0.Name, appScore));
        }

        string? platId = null; double platScore = 0;
        var platRank = platSig.Select(kv => (Id: kv.Key, Score: NoisyOr(kv.Value))).OrderByDescending(x => x.Score).FirstOrDefault();
        if (platRank.Id != null && platRank.Score >= MinCandidate) { platId = platRank.Id; platScore = platRank.Score; }

        string? pubId = null; double pubScore = 0;
        var pubRank = pubSig.Select(kv => (Id: kv.Key, Score: NoisyOr(kv.Value))).OrderByDescending(x => x.Score).FirstOrDefault();
        if (pubRank.Id != null && pubRank.Score >= MinCandidate) { pubId = pubRank.Id; pubScore = pubRank.Score; }

        // --- kind ---
        EntryKind kind;
        if (app0 != null) kind = app0.Kind switch { "game" => EntryKind.Game, "launcher" => EntryKind.Launcher, "webapp" => EntryKind.WebApp, _ => EntryKind.Program };
        else if (game && platId != null) kind = EntryKind.Game;
        else if (pubId != null || platId != null) kind = EntryKind.Program;
        else kind = EntryKind.Unknown;

        // A Chrome web app is not "made by Google", and a GOG/Steam game is not "published by GOG/Steam" (the game's real publisher is unknown here).
        if (kind is EntryKind.WebApp or EntryKind.Game) { pubId = null; pubScore = 0; }

        // --- overall confidence ---
        double score = app0 != null ? appScore
            : platId != null ? platScore
            : pubId != null ? pubScore * 0.85
            : 0;
        var level = score >= HighThreshold ? ConfidenceLevel.High : score >= MediumThreshold ? ConfidenceLevel.Medium : ConfidenceLevel.Low;

        // --- names ---
        string? appName = app0?.Name;
        if (appName == null && kind == EntryKind.Game) appName = dynamicGameName ?? Path.GetFileNameWithoutExtension(f.FileName);
        string? platName = platId == null ? null : _platById.TryGetValue(platId, out var pp) ? pp.Name : adHocNames.GetValueOrDefault(platId);
        string? pubName = pubId == null ? null : _pubById[pubId].Name;

        string? catId = app0?.CategoryId;
        if (catId == null && kind == EntryKind.Game && _catById.ContainsKey("games")) catId = "games";
        if (catId == null && kind == EntryKind.WebApp && _catById.ContainsKey("web-apps")) catId = "web-apps";
        string? catName = catId != null && _catById.TryGetValue(catId, out var cat) ? cat.NameFor(_lang) : null;

        var evidence = new List<EvidenceItem>();
        if (app0 != null) evidence.AddRange(appSig[app0.Id]);
        if (platId != null) evidence.AddRange(platSig[platId]);
        if (pubId != null) evidence.AddRange(pubSig[pubId]);
        if (f.Installed is { } im) evidence.Add(new("installed-record", $"{im.App.Name} (by {im.By})", 0));

        return new Classification(kind, app0?.Id, appName, pubId, pubName, platId, platName, catId, catName,
            Math.Round(score, 3), level, evidence.OrderByDescending(e => e.Weight).ToList());
    }

    private static Classification FromUser(ResolvedUserRule r) => new(
        r.Kind ?? (r.PlatformName != null ? EntryKind.Game : EntryKind.Program),
        null, r.AppName, null, r.PublisherName, null, r.PlatformName, null, r.CategoryName,
        1.0, ConfidenceLevel.High, [new EvidenceItem("user-rule", r.Name, 1.0)], r.Id, r.FolderId);
}
