using Playnite.SDK;

namespace AureliaSteam
{
    internal static class Loc
    {
        internal static string Text(string key, params object[] values)
        {
            string text = ResourceProvider.GetString("LOCAureliaSteam" + key);
            return values.Length == 0 ? text : string.Format(text, values);
        }
    }
}
