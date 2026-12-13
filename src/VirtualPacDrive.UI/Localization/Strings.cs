namespace VirtualPacDrive.UI.Localization;

/// <summary>The texts, English and Dutch side by side. A key that is used in a window or in code must be here (a test checks that).</summary>
internal static partial class Strings
{
    private static readonly Dictionary<string, (string En, string Nl)> Table = Build();

    public static bool TryGet(string key, out (string En, string Nl) text) => Table.TryGetValue(key, out text);

    public static IReadOnlyCollection<string> Keys => Table.Keys;

    private static Dictionary<string, (string En, string Nl)> Build()
    {
        var table = new Dictionary<string, (string En, string Nl)>(StringComparer.Ordinal);
        Fill(table);
        return table;
    }

    private static partial void Fill(Dictionary<string, (string En, string Nl)> t);
}
