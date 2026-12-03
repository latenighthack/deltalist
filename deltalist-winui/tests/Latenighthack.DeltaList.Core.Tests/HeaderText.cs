using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Latenighthack.DeltaList.Tests;

internal static class HeaderText
{
    public static string Read()
    {
        var path = typeof(HeaderText).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "DeltaListHeader").Value!;
        return Regex.Replace(File.ReadAllText(path), @"/\*.*?\*/", "", RegexOptions.Singleline);
    }

    public static List<(string Name, int Value)> EnumValues(string header, string prefix) =>
        Regex.Matches(header, $@"\b{prefix}(\w+)\s*=\s*(\d+)")
            .Select(m => (m.Groups[1].Value, int.Parse(m.Groups[2].Value))).ToList();

    public static string Pascal(string upperSnake) =>
        string.Concat(upperSnake.Split('_').Select(p => p[..1] + p[1..].ToLowerInvariant()));

    public static List<string> FunctionNames(string header) =>
        Regex.Matches(header, @"\b(dl_[a-z_]+)\(").Select(m => m.Groups[1].Value).Distinct().ToList();
}
