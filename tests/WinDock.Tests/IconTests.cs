using WinDock.Controls;
using Xunit;

namespace WinDock.Tests;

public class IconTests
{
    private static IEnumerable<string> ListedNames()
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "tools", "lucide-icons.txt"))) dir = Path.GetDirectoryName(dir)!;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!, "tools", "lucide-icons.txt"))
            .Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries);
    }

    [Fact]
    public void Every_listed_icon_is_generated() =>
        Assert.Empty(ListedNames().Where(n => !LucideIcons.PathData.ContainsKey(n)));

    [Fact]
    public void Every_icon_parses_to_a_geometry() =>
        Sta.Run(() => Assert.Empty(LucideIcons.PathData.Keys.Where(k => Icon.GetGeometry(k) is null)));

    [Fact]
    public void Unknown_icon_has_no_geometry() =>
        Sta.Run(() => Assert.Null(Icon.GetGeometry("nao-existe")));
}
