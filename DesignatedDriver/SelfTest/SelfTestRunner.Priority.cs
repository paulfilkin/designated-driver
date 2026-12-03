using DesignatedDriver.Core;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Start work's order (issue 97): by the repository's priority labels, highest first, then by number, with
/// unlabelled issues last; by number alone when no priority labels are set.
/// </summary>
public static partial class SelfTestRunner
{
    private static void PriorityChecks(Action<bool, string> check)
    {
        IReadOnlyList<string> priorities = ["priority: must", "priority: should", "priority: could"];
        var issues = new (int Number, string[] Labels)[]
        {
            (7, ["feature"]),
            (3, ["priority: could"]),
            (9, ["bug", "priority: must"]),
            (2, ["priority: should", "docs"]),
            (5, ["priority: must"]),
            (1, []),
        };
        static List<int> Numbers(IEnumerable<(int Number, string[] Labels)> list) => [.. list.Select(i => i.Number)];

        var ordered = IssuePriority.Order(issues, i => i.Labels, i => i.Number, priorities);
        check(Numbers(ordered).SequenceEqual([5, 9, 2, 3, 1, 7]),
            "Priority: issues are listed by their priority label in the given order, then by number, and those with none come last, by number");
        check(Numbers(IssuePriority.Order(issues, i => i.Labels, i => i.Number, [])).SequenceEqual([1, 2, 3, 5, 7, 9]),
            "Priority: with no priority labels set, the order is by number as before");

        check(IssuePriority.Rank(["priority: could", "priority: must"], priorities) == 0 && IssuePriority.Label(["priority: could", "priority: must"], priorities) == "priority: must",
            "Priority: an issue with two priority labels ranks by the higher, and that is the label shown first");
        check(IssuePriority.Rank(["Priority: Should"], priorities) == 1 && IssuePriority.Label(["Priority: Should"], priorities) == "Priority: Should"
            && IssuePriority.Rank(["bug"], priorities) == 3 && IssuePriority.Label(["bug"], priorities) == "",
            "Priority: labels match without regard to case and keep the issue's spelling; an issue with none ranks after every priority");

        check(IssuePriority.Parse("priority: must\r\n\r\n  priority: should  \nPriority: Must\npriority: could\n").SequenceEqual(["priority: must", "priority: should", "priority: could"])
            && IssuePriority.Parse("  \n").Count == 0,
            "Priority: the Settings box gives one label per line, blank lines and repeats dropped, in the order typed");

        var old = Settings.Parse("{\"repositories\":[{\"owner\":\"example-org\",\"name\":\"example-app\"}]}").Repositories.Single();
        var saved = new Settings { Repositories = [new RepositorySettings { Owner = "example-org", Name = "example-app", PriorityLabels = [.. priorities] }] };
        var back = Settings.Parse(saved.ToJson()).Repositories.Single();
        check(old.PriorityLabels.Count == 0 && back.PriorityLabels.SequenceEqual(priorities) && saved.ToJson().Contains("\"priorityLabels\"", StringComparison.Ordinal),
            "Priority: the labels are saved with the repository's settings, and an entry saved before the setting existed has none");
    }
}
