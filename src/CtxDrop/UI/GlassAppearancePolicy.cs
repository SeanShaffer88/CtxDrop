namespace CtxDrop.UI;

/// <summary>Pure decisions for Windows glass. This class does not read Windows preferences or touch a window.</summary>
internal static class GlassAppearancePolicy
{
    internal enum State { NotRequested, Requested, Unsupported, HighContrast, CompositionUnavailable, TransparencyDisabled, TransparencyUnknown, NativeFailure }

    internal static State Evaluate(string? theme, bool supported, bool composition, bool? transparency, bool highContrast, bool nativeSucceeded = true)
    {
        if (theme != "glass") return State.NotRequested;
        if (highContrast) return State.HighContrast;
        if (!supported) return State.Unsupported;
        if (!composition) return State.CompositionUnavailable;
        if (transparency is null) return State.TransparencyUnknown;
        if (!transparency.Value) return State.TransparencyDisabled;
        return nativeSucceeded ? State.Requested : State.NativeFailure;
    }

    internal static int BackgroundOpacity(int saved) => Math.Clamp(saved, 40, 95);
    internal static double WindowOpacity(string? theme, int savedTileOpacity) => theme == "glass" ? 1 : Math.Clamp(savedTileOpacity, 25, 100) / 100.0;
}
