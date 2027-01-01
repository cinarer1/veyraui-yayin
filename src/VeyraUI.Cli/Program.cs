using VeyraUI.Cli;
using VeyraUI.Core;

Console.OutputEncoding = System.Text.Encoding.UTF8;
if (!OperatingSystem.IsWindows())
{
    Console.WriteLine("Bu araç yalnızca Windows'ta çalışır.");
    return 2;
}

var cmd = args.FirstOrDefault()?.ToLowerInvariant() ?? "help";
var dataArg = Commands.Opt(args, "--data");
var paths = (dataArg != null ? new VeyraUIPaths(dataArg) : VeyraUIPaths.ForLocalAppData());

try
{
    return cmd switch
    {
        "selftest" => SelfTest.Run(args.Contains("--keep")),
        "scan" => Commands.Scan(paths.EnsureCreated()),
        "status" => Commands.Status(paths.EnsureCreated()),
        "template" => Commands.Template(paths.EnsureCreated(), args),
        "classify" => ClassifyCommand.Run(paths.EnsureCreated(), args),
        "teach" => ClassifyCommand.Teach(paths.EnsureCreated(), args),
        "bind-auto" => ClassifyCommand.BindAuto(paths.EnsureCreated()),
        "sig" => ClassifyCommand.Sig(args),
        "plan" => PlanCommands.Plan(paths.EnsureCreated(), args),
        "apply" => PlanCommands.Apply(paths.EnsureCreated(), args),
        "undo" => PlanCommands.Undo(paths.EnsureCreated(), args),
        "history" => PlanCommands.History(paths.EnsureCreated()),
        "folders" => PlanCommands.Folders(paths.EnsureCreated(), args),
        "bind" => PlanCommands.Bind(paths.EnsureCreated(), args),
        "backup" => PlanCommands.Backup(paths.EnsureCreated(), args),
        "icon" => IconCommands.Run(paths.EnsureCreated(), args),
        "diag" => Diag.Run(paths.EnsureCreated(), args),
        "pack" => ClassifyCommand.Pack(args),
        _ => Commands.Help(),
    };
}
catch (Exception e)
{
    Console.WriteLine("BEKLENMEYEN HATA: " + e);
    return 99;
}
