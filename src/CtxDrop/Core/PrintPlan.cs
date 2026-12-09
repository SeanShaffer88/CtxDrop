namespace CtxDrop.Core;

/// <summary>One send of one file to the printer. A file with 3 copies is 3 sends.</summary>
public sealed record PrintSend(InputItem Item);

/// <summary>
/// The ordered sends of a print run: drop order, each file repeated for its copies.
/// The plan is pure, so the order is testable without a printer; the handler sends
/// each entry through the platform layer, one file's job at a time.
/// </summary>
public static class PrintPlan
{
    public const int MaxCopies = 10;

    public static List<PrintSend> Build(IReadOnlyList<InputItem> items, int copies)
    {
        copies = Math.Clamp(copies, 1, MaxCopies);
        var sends = new List<PrintSend>(items.Count * copies);
        foreach (var item in items)
            for (int n = 0; n < copies; n++)
                sends.Add(new PrintSend(item));
        return sends;
    }
}
