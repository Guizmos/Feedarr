using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserGameParsingTests
{
    private readonly TitleParser _parser = new();

    [Theory]
    [InlineData("Chernobylite Complete Edition – v49411 + 11 DLCs_Bonuses [FitGirl Repack]",
        "Chernobylite Complete Edition", "Chernobylite", "complete", "included_dlcs")]
    [InlineData("FINAL.FANTASY.FFX.FFX-2.HD.Remaster.Build.25501027.60FPS.ENG.JAP.MULTi.PORTABLE-SquishyFox",
        "FINAL FANTASY FFX FFX-2 HD Remaster", "FINAL FANTASY FFX FFX-2 HD", "remaster", null)]
    [InlineData("Crimson.Desert.Enhanced.Edition.v2.07.01.(DLC.Inclus.Charting.the.Unknown)-ElAmigos",
        "Crimson Desert Enhanced Edition", "Crimson Desert", "enhanced", "included_dlcs")]
    [InlineData("The.Crew.v1.2.0.0.OFFLINE-NOTAG", "The Crew", "The Crew", null, null)]
    [InlineData("Mafia.II.Definitive.Edition.incl.Upd.1.FRENCH-Mephisto",
        "Mafia II Definitive Edition", "Mafia II", "definitive", null)]
    [InlineData("Mafia.III.Definitive.Edition.incl.Upd.1.FRENCH-Mephisto",
        "Mafia III Definitive Edition", "Mafia III", "definitive", null)]
    [InlineData("KINGDOM.HEARTS.HD.1.5+2.5.ReMIX.Build.15194255.MULTi6.REPACK-VHSTaPE",
        "KINGDOM HEARTS HD 1.5+2.5 ReMIX", "KINGDOM HEARTS HD 1.5+2.5 ReMIX", null, null)]
    [InlineData("Forge.2027.Ultimate.Bundle.Build.2030.60FPS", "Forge 2027 Ultimate Bundle", "Forge 2027",
        "ultimate bundle", "commercial_bundle")]
    [InlineData("Forge.3.Remake.Build.123456.120FPS", "Forge 3 Remake", "Forge 3", "remake", null)]
    [InlineData("Forge.3.[DLC: Lunar Frontier].Build.123456.120FPS",
        "Forge 3 [DLC Lunar Frontier]", "Forge 3 [DLC Lunar Frontier]", "dlc", null)]
    [InlineData("Offline.Build.Your.World", "Offline Build Your World", "Offline Build Your World", null, null)]
    public void ParseAndPropose_SeparatesDistributionFromIdentity(string raw, string title, string query,
        string? edition, string? content)
    {
        var parsed = _parser.Parse(raw, UnifiedCategory.JeuWindows);
        var scope = GameSearchScope.Read(raw);
        var context = GameCandidateAdapter.Context(raw, scope: scope);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(query, Assert.Single(context.Queries).Title);
        Assert.Null(parsed.Year);
        Assert.Equal(edition, context.GameEdition);
        Assert.Equal(content, scope.Content);
    }

    // An unbracketed four-digit game number is retained unless independent date evidence exists.
    [Theory]
    [InlineData("Gears.of.War.Reloaded.Update.v1.0.1.3741586.AIO-Mephisto", "Gears of War Reloaded")]
    [InlineData("Forza.Horizon.6.online.fix.(2026)", "Forza Horizon 6")]
    [InlineData("Mortal Shell II update 93241.H1 - 93241.H2", "Mortal Shell II")]
    [InlineData("rune-until.dawn", "until dawn")]
    [InlineData("Legacy.Of.Kain.Defiance.Remastered.v1.0.7.MULTi9.REPACK-KaOs", "Legacy Of Kain Defiance Remastered")]
    public void Parse_PreservesWorkScopeWhileRemovingDistributionSuffix(string raw, string expected)
    {
        Assert.Equal(expected, _parser.Parse(raw, UnifiedCategory.JeuWindows).TitleClean);
    }

    [Theory]
    [InlineData("Professor.Layton.and.the.New.World.of.Steam-RUNE", "Professor Layton and the New World of Steam")]
    [InlineData("Example.v1.2.Steam-RUNE", "Example")]
    public void Parse_StorefrontRequiresDistributionEvidence(string raw, string title)
    {
        Assert.Equal(title, new TitleParser().Parse(raw, UnifiedCategory.JeuWindows).TitleClean);
    }

    [Theory]
    [InlineData(
        "Machine Tower 2984: Supporter Pack-FitGirl Repack (v1.0.0) + (Bonus OST)",
        "Machine Tower 2984")]
    [InlineData(
        "Resident Evil 4 (2023): Gold Edition v1.5.0.0 (Denuvoless) + 26 DLCs + 3 Bonus OSTs - FitGirl Repack",
        "Resident Evil 4")]
    [InlineData(
        "Lapin.Malin.Maternelle.3.2000.FRENCH.v3.0.WinMac.PREACTIVE-NOTAG",
        "Lapin Malin Maternelle 3 2000")]
    [InlineData(
        "Mewgenics.2026.MULTI.1.0.WIN.ISO-TENOKE",
        "Mewgenics 2026")]
    [InlineData(
        "Sid.Meiers.Civilization.VII.2025.MULTI.v1.3.2.+29.DLC.+Multiplayer.Linux.PREACTIVE-LinuxRuleZ",
        "Sid Meiers Civilization VII 2025")]
    [InlineData(
        "The.Sims.4.Digital.Deluxe.Edition.2014.MULTI.v1.121.361.1020.+All.DLC.Linux.PREACTIVE.anadius-LAiN",
        "The Sims 4")]
    public void Parse_GameTitles_CleansKnownNoisyPatterns(string raw, string expectedTitleClean)
    {
        var parsed = _parser.Parse(raw, UnifiedCategory.JeuWindows);

        Assert.Equal(expectedTitleClean, parsed.TitleClean);
    }
}
