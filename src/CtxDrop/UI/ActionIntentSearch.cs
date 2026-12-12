using CtxDrop.Core;
namespace CtxDrop.UI;
/// <summary>English intent phrases that make actions searchable without their catalog names.</summary>
internal static class ActionIntentSearch
{
    public static bool Matches(DropAction action, IReadOnlyList<string> words) => ActionMenuSearch.Matches(action, words);
}
