using System.Security.Cryptography;
using System.Text;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.RemoteRules;
using VeyraUI.Presentation;
using VeyraUI.Presentation.Demo;
using VeyraUI.Presentation.Rules;
using VeyraUI.Presentation.ViewModels;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public static class Stage9Tests
{
    private static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly string PublicKey = Key.ExportSubjectPublicKeyInfoPem();

    /// <summary>A layer that teaches the demo's unknown tool.</summary>
    private static byte[] Pack(long version, string extra = "", string field = "fileName", ECDsa? key = null, string appId = "my-tool")
        => SignedPack.Sign(Encoding.UTF8.GetBytes($$"""
            {"schemaVersion":1,"packId":"remote","version":"{{version}}",{{extra}}
             "apps":[{"id":"{{appId}}","name":"Remote Tool","kind":"program","rules":[{"weight":0.95,"all":[{"field":"{{field}}","op":"contains","value":"My Tool"}]}]}]}
            """), key ?? Key);

    private static void Temp(Action<string> body)
    {
        var dir = Directory.CreateTempSubdirectory("veyraui-rules-").FullName;
        try { body(dir); } finally { Directory.Delete(dir, true); }
    }

    private static RemotePackStore Store(string dir) => new(dir, PublicKey, RulePackLoader.LoadBuiltin(), new Version(0, 1, 0));

    private static void Rejected(PackRejection why, Action action)
    {
        try { action(); }
        catch (PackRejectedException e) { Eq(why, e.Reason); return; }
        throw new Exception("accepted, expected " + why);
    }

    private sealed class Downloader(Func<byte[]> content) : IRulePackDownloader
    {
        public Task<byte[]> DownloadAsync(string url) => Task.FromResult(content());
    }

    private sealed class Ui : IDialogService, IFilePicker, IShellService
    {
        public bool Answer = true;
        public int Asked;
        public Task<bool> ShowAsync(DialogViewModel d) { Asked++; return Task.FromResult(Answer); }
        public string? PickFile(string title, string filter) => null;
        public string? PickSaveFile(string title, string filter, string suggestedName) => null;
        public void OpenFolder(string path) { }
    }

    public static void Register()
    {
        Add("rules pack: signing remains compatible with existing clients", () =>
        {
            var payload = Encoding.UTF8.GetBytes("sample");
            var envelope = SignedPack.Sign(payload, Key);
            using var doc = System.Text.Json.JsonDocument.Parse(envelope);
            var signature = Convert.FromBase64String(doc.RootElement.GetProperty("signature").GetString()!);
            byte[] signed = [.. Encoding.ASCII.GetBytes(VeyraUI.Core.LegacyCompatibility.SignatureContext), .. payload];
            True(Key.VerifyData(signed, signature, HashAlgorithmName.SHA256));
        });
        Add("rules pack: only a correct signature from the right key is accepted", () => Temp(dir =>
        {
            var store = Store(dir);
            var good = Pack(1);
            Eq(1L, store.Preview(good).Version);
            using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            Rejected(PackRejection.BadSignature, () => store.Preview(Pack(1, key: other)));
            var changed = good.ToArray(); changed[20] = (byte)(changed[20] == 'A' ? 'B' : 'A');
            Rejected(PackRejection.BadSignature, () => store.Preview(changed));
            Rejected(PackRejection.BadSignature, () => store.Preview("not json"u8.ToArray()));
            Rejected(PackRejection.BadSignature, () => store.Preview(new byte[SignedPack.MaxBytes + 1]));
            Rejected(PackRejection.NotConfigured, () => new RemotePackStore(dir, null, RulePackLoader.LoadBuiltin()).Preview(good));
        }));

        Add("rules pack: older, invalid or too new packs are refused", () => Temp(dir =>
        {
            var store = Store(dir);
            store.Install(store.Preview(Pack(5)));
            Rejected(PackRejection.NotNewer, () => store.Preview(Pack(5)));
            Rejected(PackRejection.NotNewer, () => store.Preview(Pack(4)));
            Rejected(PackRejection.NeedsNewerApp, () => store.Preview(Pack(6, "\"minAppVersion\":\"9.0.0\",")));
            Rejected(PackRejection.Invalid, () => store.Preview(Pack(6, field: "registry")));
            Rejected(PackRejection.Invalid, () => store.Preview(Pack(6, appId: "Bad Id")));
            Eq(5L, store.InstalledVersion);
        }));

        Add("rules pack: layered over the built-in one; a tampered file is ignored; removable", () => Temp(dir =>
        {
            var store = Store(dir);
            var builtin = RulePackLoader.LoadBuiltin().Apps.Count;
            store.Install(store.Preview(Pack(1)));
            Eq(builtin + 1, store.Effective.Apps.Count);
            var file = Path.Combine(dir, "rules.signed.json");
            File.WriteAllBytes(file, Pack(2, key: ECDsa.Create(ECCurve.NamedCurves.nistP256)));
            Eq(builtin, store.Effective.Apps.Count, "foreign file ignored");
            Eq(0L, store.InstalledVersion);
            store.Remove();
            True(!File.Exists(file));
        }));

        Add("rules sheets: CSV tabs become a valid layer; quoted cells and mistakes are handled", () => Temp(dir =>
        {
            File.WriteAllText(Path.Combine(dir, "publishers.csv"), "\uFEFFid,name,aliases\r\np1,\"Acme, Inc.\",Acme;ACME Soft\r\n\r\n");
            File.WriteAllText(Path.Combine(dir, "apps.csv"), "id,name,publisherId,categoryId,platformId,kind\na1,\"The \"\"Best\"\" App\",p1,,,\n");
            File.WriteAllText(Path.Combine(dir, "rules.csv"), "owner,ownerId,group,weight,field,op,value\napp,a1,x,\"0,9\",exeName,equals,a.exe\napp,a1,x,\"0,9\",company,contains,acme\napp,a1,y,0.5,url,startsWith,a://\n");
            var p = SheetImport.FromFolder(dir, 7);
            Eq("Acme, Inc.", p.Publishers.Single().Name);
            Eq("The \"Best\" App", p.Apps.Single().Name);
            Eq("2,1", string.Join(",", p.Apps.Single().Rules.Select(r => r.All.Count)));
            Eq(0, RulePackLoader.Validate(RulePackLoader.Merge(RulePackLoader.LoadBuiltin(), p)).Count);
            File.AppendAllText(Path.Combine(dir, "rules.csv"), "app,missing,z,0.5,url,equals,b://\n");
            try { SheetImport.FromFolder(dir, 7); throw new Exception("accepted a dangling rule"); }
            catch (FormatException) { }
        }));

        Add("channel: only https site addresses give update and rule addresses", () =>
        {
            Eq("https://u.github.io/d/updates", RulesChannel.Under("https://u.github.io/d/\r\n", "updates"));
            Eq(null, RulesChannel.Under("http://u.github.io/d", "updates"));
            Eq(null, RulesChannel.Under(null, "updates"));
            Eq("https://raw.githubusercontent.com/o/r/main/rules.signed.json", RulesChannel.RulesFileIn("https://github.com/o/r"));
            Eq(null, RulesChannel.RulesFileIn("https://example.com/o/r"));
            Eq("https://github.com/cinarer1/veyraui-yayin", RulesChannel.UpdateAddress);
        });

        Add("ui links: kind and name are readable", () =>
        {
            using var env = DemoEnvironment.Create("tr");
            var ui = new Ui();
            using var s = new AppServices(env.Backend, new ImmediateDispatcher(), ui, ui, ui) { ToastLifetimeMs = 0 };
            Loc.Instance.SetLanguage("tr");
            env.Backend.ApplyTemplate(Core.Folders.FolderTemplates.Default(true));
            env.Backend.BindLaunchers("Oyunlar/Başlatıcılar");
            var page = new PlatformsViewModel(s);
            page.OnShownAsync().GetAwaiter().GetResult();
            True(page.Bindings.All(b => b.Kind != "Category"), "english kind");
            True(page.Bindings.Any(b => b.Kind == "Kategori" && b.Key == "Geliştirme"), string.Join(",", page.Bindings.Select(b => b.Key)));
            True(page.Bindings.Any(b => b.Key == "Başlatıcılar"));
        });

        Add("ui rules: nothing installs without a yes; installing changes recognition, moves nothing", () =>
        {
            using var env = DemoEnvironment.Create("en");
            env.Backend.RulesChannel = new RulesChannel(PublicKey, "https://example.invalid/rules.json");
            var ui = new Ui();
            using var s = new AppServices(env.Backend, new ImmediateDispatcher(), ui, ui, ui) { ToastLifetimeMs = 0 };
            Loc.Instance.SetLanguage("en");
            var bytes = Pack(3);
            var vm = new RulesViewModel(s, new Downloader(() => bytes));
            s.RefreshAsync().GetAwaiter().GetResult();
            var files = string.Join(",", Directory.GetFiles(env.Desktop, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
            string Recognised() => s.Snapshot!.Results.First(r => r.Shortcut.FileName == "My Tool.lnk").Result.AppName ?? "";

            ui.Answer = false; vm.CheckCommand.ExecuteAsync().GetAwaiter().GetResult();
            True(ui.Asked == 1 && !vm.HasDownload);
            ui.Answer = true; vm.CheckCommand.ExecuteAsync().GetAwaiter().GetResult();
            True(vm.HasDownload && vm.StatusText.Contains('3'), vm.StatusText);
            Eq("Remote Tool", Recognised());
            Eq(files, string.Join(",", Directory.GetFiles(env.Desktop, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)));
            vm.RemoveCommand.ExecuteAsync().GetAwaiter().GetResult();
            True(!vm.HasDownload && Recognised() != "Remote Tool");
            bytes = [1, 2, 3];
            vm.CheckCommand.ExecuteAsync().GetAwaiter().GetResult();
            Eq(Strings.En["RulesBadSignature"], s.Toasts.Last().Text);
        });
    }
}
