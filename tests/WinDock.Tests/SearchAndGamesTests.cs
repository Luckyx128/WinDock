using WinDock.Services;
using Xunit;

namespace WinDock.Tests;

public class SearchAndGamesTests
{
    [Theory]
    [InlineData("Configurações", "configuracoes")]
    [InlineData("  ÁRVORE ", "arvore")]
    [InlineData("", "")]
    public void Search_ignores_case_and_accents(string input, string expected) =>
        Assert.Equal(expected, QuickSearchService.Normalize(input));

    [Fact]
    public void Settings_are_found_without_accents()
    {
        var top = new QuickSearchService().Search("tema automatico", Array.Empty<QuickSearchResult>()).First();
        Assert.Equal("Tema automático", top.Title);
        Assert.Equal(QuickSearchKind.Setting, top.Kind);
    }

    [Fact]
    public void Title_prefix_ranks_above_a_match_inside_a_word()
    {
        var prefix = new QuickSearchResult { Title = "Temas", Kind = QuickSearchKind.Setting };
        var inside = new QuickSearchResult { Title = "Sistema", Kind = QuickSearchKind.Setting };
        var service = new QuickSearchService();
        var results = service.Search("tem", new[] { inside, prefix });
        Assert.True(results.IndexOf(results.First(r => r.Title == "Temas")) < results.IndexOf(results.First(r => r.Title == "Sistema")));
    }

    [Fact]
    public void Nonsense_finds_nothing() =>
        Assert.Empty(new QuickSearchService().Search("xyzqwk", Array.Empty<QuickSearchResult>()));

    [Fact]
    public void Epic_manifests_become_games_and_apps_are_skipped()
    {
        string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "windock-epic-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.item"),
                "{\"DisplayName\":\"Jogo\",\"AppName\":\"Fig\",\"CatalogNamespace\":\"ns\",\"CatalogItemId\":\"id\",\"InstallSize\":1073741824,\"AppCategories\":[\"games\"]}");
            File.WriteAllText(Path.Combine(dir, "b.item"), "{\"DisplayName\":\"Unreal Engine\",\"AppName\":\"UE\",\"AppCategories\":[\"engines\"]}");
            File.WriteAllText(Path.Combine(dir, "c.item"), "{\"DisplayName\":\"Pela metade\",\"AppName\":\"Half\",\"bIsIncompleteInstall\":true,\"AppCategories\":[\"games\"]}");
            File.WriteAllText(Path.Combine(dir, "d.item"), "não é json");

            var game = Assert.Single(GameLibraryService.LoadEpicGames(dir));
            Assert.Equal("Jogo", game.Name);
            Assert.Equal("Epic", game.Source);
            Assert.False(game.IsSteam);
            Assert.True(game.AppId < 0);
            Assert.Equal("1,0 GB", game.SizeFormatted.Replace('.', ','));
            Assert.Equal("com.epicgames.launcher://apps/ns%3Aid%3AFig?action=launch&silent=true", game.LaunchUri);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Epic_per_user_launcher_installs_become_games()
    {
        string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "windock-eglv2-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        try
        {
            string game = Directory.CreateDirectory(Path.Combine(dir, "Jogos", "Fig")).FullName;
            string q(string s) => s.Replace("'", "\"").Replace("\\", "\\\\");
            File.WriteAllText(Path.Combine(dir, "installations.jsonl"),
                "{\"version\":1,\"entries\":3}\n" +
                q($"{{'complete':true,'dir':'{game}','namespace':'ns','itemId':'item1','artifactId':'app1','launchExecutable':'fig.exe'}}") + "\n" +
                q($"{{'complete':false,'dir':'{game}','namespace':'ns','itemId':'item2','artifactId':'app2'}}") + "\n" +
                q($"{{'complete':true,'dir':'{game}','namespace':'ns','itemId':'tool','artifactId':'app3'}}") + "\n");
            Directory.CreateDirectory(Path.Combine(dir, "cache", "prod"));
            File.WriteAllText(Path.Combine(dir, "cache", "prod", "catalog-cache.json"), q(
                "{'items':{'item1':{'item':{'title':'Jogo Fig','categories':[{'path':'games'}]}}," +
                "'tool':{'item':{'title':'Ferramenta','categories':[{'path':'applications'}]}}}}"));
            File.WriteAllText(Path.Combine(dir, "cache", "disk-size-cache.json"),
                q("{'entries':[{'app_id':{'appName':'app1'},'bytes':2147483648.0}]}"));

            var g = Assert.Single(GameLibraryService.LoadEpicV2Games(dir, null));
            Assert.Equal("Jogo Fig", g.Name);
            Assert.Equal("Epic", g.Source);
            Assert.Equal("2,0 GB", g.SizeFormatted.Replace('.', ','));
            Assert.Equal("com.epicgames.launcher://apps/ns%3Aitem1%3Aapp1?action=launch&silent=true", g.LaunchUri);
        }
        finally { Directory.Delete(dir, true); }
    }
}
