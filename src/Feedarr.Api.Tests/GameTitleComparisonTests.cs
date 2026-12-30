using System.Text.Json;
using Feedarr.Api.Services.Matching;

namespace Feedarr.Api.Tests;

public sealed class GameTitleComparisonTests
{
    [Theory]
    [InlineData("Saga 40000 Rogue Trader", "Saga 40,000: Rogue Trader", true)]
    [InlineData("Moon Quest II", "Moon Quest 2", true)]
    [InlineData("Moon Quest II", "Moon Quest 3", false)]
    [InlineData("I Quest", "1 Quest", false)]
    [InlineData("King s Quest", "King’s Quest", true)]
    [InlineData("Quest HD 1.5+2.5", "Quest HD 1.5 + 2.5", true)]
    [InlineData("Quest HD 1.5+2.5", "Quest HD 1.5 2.5", false)]
    [InlineData("Quest 1.2 3", "Quest 1 2.3", false)]
    [InlineData("Quest 1.1 1", "Quest 1 1.1", false)]
    [InlineData("Quest 1234", "Quest 1,234", true)]
    [InlineData("Quest 1234", "Quest 12,34", false)]
    public void ComparesOrderedNumericTitles(string release, string catalogue, bool expected) =>
        Assert.Equal(expected, GameTitleComparison.Equivalent(release, catalogue));

    [Theory]
    [InlineData("Moon Quest MQX MQX-2 HD", "Bundle", "MQX-2", true)]
    [InlineData("Moon Quest MQX MQX-2 HD", "Bundle", "MQX-3", false)]
    [InlineData("Moon Quest MQX MQX-2 HD", "Remaster", "MQX-2", false)]
    [InlineData("Moon Quest MQX-2 MQX HD", "Bundle", "MQX-2", false)]
    [InlineData("Moon Quest MQX-2 HD", "Bundle", "MQX-2", false)]
    public void AbbreviatedBundleRequiresBothOwnedComponentsInOrder(string query, string kind, string alias, bool expected)
    {
        const string name = "Moon Quest X/X-2 HD Remaster";
        var data = JsonSerializer.SerializeToElement(new[] { new
        {
            id = 1, name, platforms = new[] { 6 }, game_type = new { type = kind },
            alternative_names = new[] { new { name = "MQX" }, new { name = alias } }
        } });
        var candidate = Assert.Single(GameCandidateAdapter.Project("igdb", data)).Candidate;
        var official = new OfficialProviderTitle(name, candidate.Identity, ProviderTitleKind.ResponseTitle, ProviderTitleSource.SearchTitle);
        Assert.Equal(expected, GameTitleComparison.AbbreviatedBundle(query, candidate, official));
    }

    [Theory]
    [InlineData("Main Game", 6, true)]
    [InlineData("Update", 6, false)]
    [InlineData("Expansion", 6, false)]
    [InlineData("Main Game", 130, false)]
    public void CommercialSpellingDoesNotOverrideContentKindOrPlatform(string kind, int platform, bool expected)
    {
        var data = JsonSerializer.SerializeToElement(new[] { new
        {
            id = 1, name = "Moon Quest Enhanced Edition", platforms = new[] { platform }, game_type = new { type = kind }
        } });
        var candidate = Assert.Single(GameCandidateAdapter.Project("igdb", data)).Candidate;
        Assert.Equal(expected, GameRivalScope.Supports(GameCandidateAdapter.Context("Moon Quest Enhanced Edition"), candidate));
    }
}
