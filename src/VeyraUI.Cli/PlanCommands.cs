using VeyraUI.Core;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Model;
using VeyraUI.Core.Planning;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Safety;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Storage.Sqlite;
using VeyraUI.Windows;

namespace VeyraUI.Cli;

/// <summary>The only commands that change files on the desktop: apply, undo, folders materialize, backup restore, icon *. Each one asks first.</summary>
internal static class PlanCommands
{
    private static OrganizationPlan Build(SqliteStore store, PipelineResult p, string[] args)
    {
        var level = Commands.Opt(args, "--min-level") == "medium" ? ConfidenceLevel.Medium : ConfidenceLevel.High;
        var planner = new PlacementPlanner(store, p.Lang == "tr", p.Settings.SuggestDemoFolder);
        return PlanBuilder.Build(store, p.Desktop, p.Results, planner, new PlanOptions(level, !args.Contains("--no-subfolders"), p.Lang));
    }

    private static bool Confirm(string[] args, string question)
    {
        if (args.Contains("--yes")) return true;
        Console.Write(question + " (evet/hayır): ");
        var a = Console.ReadLine()?.Trim().ToLowerInvariant();
        return a is "evet" or "e" or "yes" or "y";
    }

    public static int Plan(VeyraUIPaths paths, string[] args)
    {
        using var store = Pipeline.OpenStore(paths);
        var p = Pipeline.Run(store, paths, args);
        var plan = Build(store, p, args);
        foreach (var l in PlanFormatter.Format(plan, p.Lang)) Console.WriteLine(l);
        if (plan.Groups.Count > 0)
        {
            Console.WriteLine("\nBildirim metinleri:");
            foreach (var g in plan.Groups) Console.WriteLine("  \"" + PlanFormatter.Question(g, p.Lang) + "\"");
        }
        var needs = plan.Skipped.Where(x => x.Reason == SkipReason.NeedsChoice).ToList();
        if (needs.Any(x => x.Detail.Contains("launcher")))
            Console.WriteLine("\nBaşlatıcılar (Steam, Epic, Riot...) için klasör seç, örnek:  veyraui bind set launchers \"Oyunlar/Başlatıcılar\"");
        if (needs.Any(x => !x.Detail.Contains("launcher")))
            Console.WriteLine("Diğerleri için bir kategori/yayıncı bağla, örnek:  veyraui bind set category \"Ofis\" \"Programlar/Ofis\"   veya   veyraui bind set publisher \"Spotify\" \"Programlar/Medya\"");
        if (store.Folders.List().Count == 0) Console.WriteLine("\nNot: henüz klasör yapın yok. Önce 'veyraui template apply' ve 'veyraui bind-auto' çalıştır.");
        if (plan.Moves.Count > 0) Console.WriteLine($"\nBu bir ÖNİZLEMEDİR, hiçbir şey değişmedi. Uygulamak için: veyraui apply --plan {plan.PlanId}");
        return 0;
    }

    public static int Apply(VeyraUIPaths paths, string[] args)
    {
        using var store = Pipeline.OpenStore(paths);
        var p = Pipeline.Run(store, paths, args);
        var plan = Build(store, p, args);
        var wanted = Commands.Opt(args, "--plan");

        foreach (var l in PlanFormatter.Format(plan, p.Lang)) Console.WriteLine(l);
        if (wanted == null) { Console.WriteLine($"\nUygulamak için planın numarasını açıkça yazmalısın: veyraui apply --plan {plan.PlanId}"); return 1; }
        if (!wanted.Equals(plan.PlanId, StringComparison.OrdinalIgnoreCase))
        { Console.WriteLine($"\nİstediğin plan ({wanted}) artık geçerli değil; masaüstü değişti. Güncel plan: {plan.PlanId}. Hiçbir şey yapılmadı."); return 1; }
        if (plan.Moves.Count == 0) { Console.WriteLine("\nTaşınacak bir şey yok."); return 0; }
        if (!Confirm(args, $"\n{plan.Moves.Count} kısayol taşınacak ve gerekirse {plan.FoldersToCreate.Count} klasör oluşturulacak. Devam edilsin mi?")) { Console.WriteLine("İptal edildi. Hiçbir şey değişmedi."); return 1; }

        var backup = new BackupService(paths.ShortcutBackups);
        var full = DesktopBackup.CreateFull(store, backup);
        Console.WriteLine($"Yedek alındı: {full.Id} ({full.Entries.Count} kısayol)");

        var journal = new SafeMover(paths.Journal);
        var mover = new ShortcutMover(store, journal, backup, p.Desktop);
        var result = new PlanExecutor(store, mover).Execute(plan, $"plan {plan.PlanId}");
        var o = result.Outcome;
        Console.WriteLine($"\nTaşınan: {o.Moved}, başarısız: {o.Failed}, atlanan: {o.Skipped}");
        foreach (var m in result.Messages) Console.WriteLine("  - " + m);

        var icons = new FolderIconManager(store, new AssetStore(paths.Assets, store), new FolderIconService(new ShellNotifier()), p.Desktop).Repair(p.Settings.FolderIconStyle);
        if (icons.Applied > 0) Console.WriteLine($"Klasör simgeleri uygulandı: {icons.Applied}");
        if (o.BatchId != Guid.Empty) Console.WriteLine($"\nGeri almak için: veyraui undo {o.BatchId.ToString("N")[..8]}");
        return o.Failed == 0 ? 0 : 2;
    }

    private static JournalBatch? FindBatch(SafeMover journal, string? idText)
    {
        var all = journal.ListBatches().Where(b => b.Completed).ToList();
        if (idText is null or "last") return all.LastOrDefault();
        return all.FirstOrDefault(b => b.Id.ToString("N").StartsWith(idText.Replace("-", ""), StringComparison.OrdinalIgnoreCase));
    }

    public static int Undo(VeyraUIPaths paths, string[] args)
    {
        using var store = Pipeline.OpenStore(paths);
        var journal = new SafeMover(paths.Journal);
        var b = FindBatch(journal, args.Skip(1).FirstOrDefault(a => !a.StartsWith("--")));
        if (b == null) { Console.WriteLine("Geri alınacak işlem bulunamadı. 'veyraui history' ile listele."); return 1; }
        Console.WriteLine($"{b.Id.ToString("N")[..8]}  {b.CreatedUtc.LocalDateTime:g}  {b.Kind}  {b.Description}  (taşınan {b.Count(EntryState.Done)}, oluşturulan klasör {b.CreatedDirectories.Count})");
        if (!Confirm(args, "Bu işlemi geri almak istiyor musun?")) { Console.WriteLine("İptal edildi."); return 1; }

        var desktop = DesktopLocations.UserDesktop();
        if (b.Kind == "move")
        {
            var o = new ShortcutMover(store, journal, new BackupService(paths.ShortcutBackups), desktop).Undo(b.Id);
            Console.WriteLine($"Geri alındı. Sorunlu: {o.Failed}");
            foreach (var m in o.Messages) Console.WriteLine("  - " + m);
            return o.Failed == 0 ? 0 : 2;
        }
        var u = journal.Undo(b.Id);
        Console.WriteLine($"Geri alındı. Kalan (boş olmadığı için silinmeyen) klasör: {u.CreatedDirectories.Count}");
        return 0;
    }

    public static int History(VeyraUIPaths paths)
    {
        var journal = new SafeMover(paths.Journal);
        var all = journal.ListBatches();
        if (all.Count == 0) { Console.WriteLine("Henüz işlem yok."); return 0; }
        foreach (var b in all)
            Console.WriteLine($"{b.Id.ToString("N")[..8]}  {b.CreatedUtc.LocalDateTime:g}  {b.Kind,-8} {(b.Completed ? "tamam " : "YARIM ")} taşınan {b.Count(EntryState.Done),3} geri alınan {b.Count(EntryState.RolledBack),3} hatalı {b.Count(EntryState.Failed),2}  {b.Description}");
        return 0;
    }

    public static int Folders(VeyraUIPaths paths, string[] args)
    {
        using var store = Pipeline.OpenStore(paths);
        var desktop = DesktopLocations.UserDesktop();
        var svc = new FolderService(store);
        var sub = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--")) ?? "list";
        if (sub == "materialize")
        {
            var all = FolderMaterializer.AllPaths(store, desktop);
            var missing = all.Where(d => !Directory.Exists(d)).ToList();
            Console.WriteLine($"{all.Count} klasör düğümü var, {missing.Count} tanesi masaüstünde henüz yok.");
            foreach (var m in missing) Console.WriteLine("  + " + Path.GetRelativePath(desktop, m));
            if (missing.Count == 0) return 0;
            if (!Confirm(args, "Bu boş klasörleri masaüstünde oluşturayım mı?")) { Console.WriteLine("İptal edildi."); return 1; }
            var r = FolderMaterializer.Materialize(store, new SafeMover(paths.Journal), desktop);
            Console.WriteLine($"Oluşturulan: {r.Created.Count}, zaten var: {r.AlreadyThere.Count}, çakışan: {r.Conflicts.Count}");
            foreach (var c in r.Conflicts) Console.WriteLine("  ! aynı adlı bir DOSYA var: " + c);
            Console.WriteLine($"Geri almak için: veyraui undo {r.Batch.Id.ToString("N")[..8]}");
            return r.Conflicts.Count == 0 ? 0 : 2;
        }
        var posF = args.Skip(2).Where(a => !a.StartsWith("--")).ToList();
        try
        {
            if (sub == "add" && posF.Count > 0)
            {
                long? parent = null;
                foreach (var seg in posF[0].Split('/', StringSplitOptions.RemoveEmptyEntries))
                    parent = (svc.FindByPath(posF[0].Split('/').TakeWhile(x => x != seg).Append(seg)) ?? svc.Create(parent, seg)).Id;
                Console.WriteLine("Klasör eklendi (veritabanında). Masaüstünde oluşturmak için: veyraui folders materialize"); return 0;
            }
            if (sub == "rename" && posF.Count > 1)
            {
                var n = svc.FindByPath(posF[0].Split('/', StringSplitOptions.RemoveEmptyEntries)) ?? throw new VeyraUIException(VeyraUIError.FolderNotFound, "Klasör bulunamadı.");
                svc.Rename(n.Id, posF[1]); Console.WriteLine("Yeniden adlandırıldı (yalnızca veritabanında; masaüstündeki gerçek klasör ayrıca ele alınır)."); return 0;
            }
            if (sub == "delete" && posF.Count > 0)
            {
                var n = svc.FindByPath(posF[0].Split('/', StringSplitOptions.RemoveEmptyEntries)) ?? throw new VeyraUIException(VeyraUIError.FolderNotFound, "Klasör bulunamadı.");
                svc.Delete(n.Id); Console.WriteLine("Klasör silindi (yalnızca boş ve veritabanında; diskteki klasöre dokunulmadı)."); return 0;
            }
        }
        catch (VeyraUIException e) { Console.WriteLine("Olmadı: " + e.Message); return 1; }
        void Walk(IReadOnlyList<FolderTreeNode> nodes, int depth)
        {
            foreach (var n in nodes)
            {
                var path = svc.GetFullPath(desktop, n.Node.Id);
                var count = store.Shortcuts.ByFolder(n.Node.Id).Count;
                Console.WriteLine($"{new string(' ', depth * 2)}{n.Node.Name}   [{(Directory.Exists(path) ? "diskte var" : "diskte yok")}, {count} kısayol{(n.Node.IconAssetId != null ? ", logolu" : "")}]");
                Walk(n.Children, depth + 1);
            }
        }
        Walk(svc.GetTree(), 0);
        return 0;
    }

    public static int Bind(VeyraUIPaths paths, string[] args)
    {
        using var store = Pipeline.OpenStore(paths);
        var pos = args.Skip(1).Where(a => !a.StartsWith("--")).ToList();
        var sub = pos.FirstOrDefault() ?? "list";
        var svc = new FolderService(store);
        switch (sub)
        {
            case "list":
                foreach (var b in store.FolderBindings.List().OrderBy(b => b.EntityKind).ThenBy(b => b.EntityKey))
                    Console.WriteLine($"#{b.Id,-3} {b.EntityKind,-9} {b.EntityKey,-24} → {string.Join("/", svc.GetSegments(b.FolderId))}");
                return 0;
            case "remove":
                if (pos.Count < 2 || !long.TryParse(pos[1], out var id)) { Console.WriteLine("Kullanım: veyraui bind remove <no>"); return 1; }
                store.FolderBindings.Delete(id); Console.WriteLine("Bağlantı silindi."); return 0;
            case "set":
                var kind = pos.ElementAtOrDefault(1);
                if (kind == null) { Console.WriteLine("Kullanım: veyraui bind set launchers \"Oyunlar/Başlatıcılar\"  |  veyraui bind set category|publisher|platform|app \"Ad\" \"Klasör/Yolu\""); return 1; }
                var special = kind is "launchers" or "other-games";
                var name = special ? null : pos.ElementAtOrDefault(2);
                var path = pos.ElementAtOrDefault(special ? 2 : 3);
                if (path == null) { Console.WriteLine("Klasör yolu eksik."); return 1; }
                try
                {
                    var b = BindingService.Set(store, kind, name, path.Split('/', StringSplitOptions.RemoveEmptyEntries), DateTimeOffset.UtcNow);
                    Console.WriteLine($"Bağlandı: {kind} {name} → {string.Join("/", svc.GetSegments(b.FolderId))}  (klasör masaüstünde, plan uygulanınca oluşur)");
                    return 0;
                }
                catch (Exception e) when (e is ArgumentException or VeyraUIException) { Console.WriteLine("Olmadı: " + e.Message); return 1; }
            default: Console.WriteLine("veyraui bind list | set ... | remove <no>"); return 1;
        }
    }

    public static int Backup(VeyraUIPaths paths, string[] args)
    {
        using var store = Pipeline.OpenStore(paths);
        var backup = new BackupService(paths.ShortcutBackups);
        var sub = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--")) ?? "list";
        switch (sub)
        {
            case "create":
                Pipeline.Run(store, paths, args);   // refresh the database first
                var m = DesktopBackup.CreateFull(store, backup);
                Console.WriteLine($"Yedek alındı: {m.Id}  ({m.Entries.Count} kısayol)  →  {paths.ShortcutBackups}");
                return 0;
            case "list":
                foreach (var b in backup.List()) Console.WriteLine($"{b.Id}  {b.CreatedUtc.LocalDateTime:g}  {b.Entries.Count,4} dosya  {b.Label}");
                return 0;
            case "restore":
                var id = args.Skip(2).FirstOrDefault();
                if (id == null) { Console.WriteLine("Kullanım: veyraui backup restore <yedek-no>"); return 1; }
                var man = backup.Load(id);
                if (man == null) { Console.WriteLine("Yedek bulunamadı."); return 1; }
                Console.WriteLine($"{man.Entries.Count} dosya için, yalnızca ESKİ YERİNDE OLMAYANLAR geri konur; var olan hiçbir dosyanın üzerine yazılmaz.");
                if (!Confirm(args, "Geri yüklensin mi?")) { Console.WriteLine("İptal edildi."); return 1; }
                var r = backup.Restore(id);
                Console.WriteLine($"Geri konan: {r.Restored}, zaten var (dokunulmadı): {r.SkippedExisting}, başarısız: {r.Failed}");
                foreach (var msg in r.Messages.Take(15)) Console.WriteLine("  - " + msg);
                return r.Failed == 0 ? 0 : 2;
            case "prune":
                var keep = int.TryParse(Commands.Opt(args, "--keep"), out var k) ? k : 10;
                Console.WriteLine($"{backup.Prune(keep)} eski yedek silindi (en yeni {keep} tanesi kaldı).");
                return 0;
            default: Console.WriteLine("veyraui backup create|list|restore <no>|prune --keep N"); return 1;
        }
    }
}
