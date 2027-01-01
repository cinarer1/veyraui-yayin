using VeyraUI.Tests;

LegacyTests.Register();
StoreTests.Register();
FolderTests.Register();
ShortcutTests.Register();
MoverTests.Register();
RecognitionTests.Register();
PlacementTests.Register();
ImagingTests.Register();
IconPlanTests.Register();
RelocatorTests.Register();
PresentationTests.Register();
Stage5Tests.Register();
Stage6Tests.Register();
Stage7Tests.Register();
Stage8Tests.Register();
Stage9Tests.Register();
Stage10Tests.Register();

var filter = args.FirstOrDefault(a => !a.StartsWith("--"));
var tests = T.All.Where(t => filter == null || t.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
var failed = 0;
foreach (var (name, body) in tests)
{
    try { body(); Console.WriteLine($"PASS  {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL  {name}\n      -> {e.GetType().Name}: {e.Message}"); }
}
Tmp.Cleanup();
Console.WriteLine($"\n{tests.Count - failed}/{tests.Count} passed");
return failed == 0 ? 0 : 1;
