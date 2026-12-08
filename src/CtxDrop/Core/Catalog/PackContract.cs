namespace CtxDrop.Core;

/// <summary>
/// The contract an external pack assembly implements. A pack is a .NET assembly placed in
/// the pack folder (see <see cref="PackLoader"/>) with one or more public, parameterless
/// implementations of this interface. Packs contribute <b>external-CLI actions only</b>:
/// declarative rows that run a tool through the normal job pipeline. A pack can never add
/// native handlers, so a broken or hostile pack can at worst define a command line that
/// runs when the user picks that action - the same trust level as the user's own custom
/// actions, and the reason packs load only from a folder the user controls.
///
/// The pack's <see cref="CtxDropPack.Id"/> becomes the pack id of every row it contributes
/// (rows cannot claim another pack's id), and row ids must not collide with built-in
/// actions or other packs. See docs/PACKS.md for a walkthrough.
/// </summary>
public interface ICtxDropPack
{
    /// <summary>Pack identity: id, display name, sections it appears under, tools it needs.</summary>
    CtxDropPack Info { get; }

    /// <summary>The external-CLI action rows this pack contributes.</summary>
    IEnumerable<ActionDescriptor> Actions { get; }
}
