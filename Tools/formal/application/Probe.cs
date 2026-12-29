using ASMLite.Editor;
using System.Globalization;

// Executed in an isolated .NET project alongside the original resolver and action
// model, plus the production declarations extracted by differential.py.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var flags = new[] { false, true };
foreach (int original in new[] { 0, 8191, 8192, 8193, 16384 })
foreach (int extra in new[] { 0, 1, 8 })
foreach (bool readable in flags)
foreach (bool complete in flags)
{
    var budget = new ASMLiteParameterBudget(original, extra, complete, readable ? null : "unreadable");
    Row($"B {original} {extra} {readable} {complete} {budget.BlocksGeneration}");
}

foreach (var state in Enum.GetValues<ASMLiteInstallationState>())
foreach (bool attached in flags)
foreach (bool expanded in flags)
foreach (bool blocked in flags)
{
    var budget = new ASMLiteParameterBudget(blocked ? 8193 : 8192, 0, true);
    var hierarchy = AsmLiteWindowActionModel.Build(state, attached, expanded, budget);
    foreach (var d in hierarchy.Descriptors)
        Row($"A {(int)state} {attached} {expanded} {blocked} {(int)d.Action} {d.IsVisible} {d.IsEnabled} {d.Confirmation.Required} {d.Execution} {d.SupportsVisibleAutomation}");
}

string[][] options = [[], ["A/B"], ["A//B"], ["A/B", "A//B"], ["A//B", "A/B", @"A\B"], ["/", " A/B "]];
foreach (string[] visible in options)
foreach (string key in new[] { "A/B", "A//B", @"A\B", " A/B ", "a/b", "/", "//", " A / B " })
{
    bool ok = ASMLiteParameterBackupPresetResolver.TryResolveExactExcludedNames(
        new[] { key }, visible, out var resolved, out _);
    if (!ok && resolved.Length != 0) throw new InvalidOperationException("Partial exclusion");
    Console.WriteLine($"E {string.Join(',', visible)}|{key}|{(ok ? resolved.Single() : "-")}");
}

// A valid prefix must not escape if a later key is absent or ambiguous.
foreach (string invalid in new[] { "missing", @"A\B" })
{
    if (ASMLiteParameterBackupPresetResolver.TryResolveExactExcludedNames(
        new[] { "valid", invalid }, new[] { "valid", "A/B", "A//B" }, out var partial, out _)
        || partial.Length != 0)
        throw new InvalidOperationException($"Exclusion batch accepted or partially applied: {invalid}");
}

static void Row(string text) => Console.WriteLine(text.Replace("True", "true").Replace("False", "false"));
