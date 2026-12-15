using System.Globalization;
using System.IO;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class WeeklyExchangeLogTests
{
    private const string Teshin = "/Lotus/Language/Syndicates/TeshinHardModeVendor";
    private const string Bird3 = "/Lotus/Language/EntratiLab/EntratiGeneral/EntratiLabVendor";
    private const string Acrithis = "/Lotus/Language/Duviri/BrowseWares";
    private const string Husks = "/Lotus/Language/Isleweaver/DuviriMurmurPostEventBrowseWares";
    private const string Kuva = "Types/Items/MiscItems/Kuva";
    private const string Cipher = "Types/Items/MiscItems/RivenIdentifier";
    private const string RivenPack = "Types/BoosterPacks/RivenModPack";
    private const string ZawRiven = "Upgrades/Mods/Randomized/RawModularMeleeRandomMod";
    private const string Buying = "Script [Info]: Dialog.lua: Dialog::CreateOkCancel(description=/Lotus/Language/Menu/PurchaseInProgress, title= leftItem=nil, rightItem=nil)";
    private const string Celebrating = "Sys [Info]: Created /Lotus/Interface/PurchaseCelebration.swf";
    private const string OpenPack = "Sys [Info]: Created /Lotus/Interface/DialogWithCards.swf";

    [Fact]
    public void TracksVendorSpecificPurchasesOnceAcrossReplayAndRestart()
    {
        DateTime start = WeeklyExchanges.WeekStart(DateTime.UtcNow);
        string path = Path.GetTempFileName();
        try
        {
            // Existing task progress predates the purchase list.
            File.WriteAllText(path, """{"Runs":[],"Marks":[]}""");
            FeedLog(new MissionRunJournal(path), start, false, BuyCheckedItems);
            var reloaded = new MissionRunJournal(path);
            FeedLog(reloaded, start, true, BuyCheckedItems);

            CheckKeys(reloaded, start, "palladino/riven-1", "palladino/cipher", "palladino/endo", "palladino/kuva",
                "teshin/cipher", "acrithis/husks-kuva", "bird3/shard");
            Assert.Empty(reloaded.ExchangeKeys("Other", start));
            Assert.Empty(reloaded.ExchangeKeys("Local", start.AddDays(7)));

            FeedLog(reloaded, start.AddHours(1), false, fixture =>
            {
                fixture.OpenPalladino();
                fixture.Buy(RivenPack, OpenPack);
                fixture.Open(Teshin);
                fixture.Buy(ZawRiven, OpenPack);
                fixture.Open(Acrithis);
                fixture.Buy(Kuva);
                fixture.Buy("Types/Recipes/Components/FormaBlueprint");
                fixture.Buy("Upgrades/Mods/Randomized/RawPistolRandomMod", OpenPack);
            });

            CheckKeys(new MissionRunJournal(path), start, "palladino/riven-1", "palladino/riven-2", "palladino/cipher", "palladino/endo",
                "palladino/kuva", "teshin/cipher", "teshin/rotation", "acrithis/husks-kuva", "acrithis/kuva",
                "acrithis/forma", "acrithis/riven", "bird3/shard");
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("Amar")]
    [InlineData("Boreal")]
    [InlineData("Nira")]
    public void OnlyCompletedRecognizedPurchasesAreMarked(string color)
    {
        DateTime start = WeeklyExchanges.WeekStart(DateTime.UtcNow);
        var journal = new MissionRunJournal();
        FeedLog(journal, start, false, fixture =>
        {
            fixture.Open(Teshin);
            fixture.Preview(ZawRiven);
            fixture.Write(Celebrating);
            fixture.Preview(Cipher);
            fixture.Write(Buying);
            fixture.Write("Script [Info]: ThemedDetailedPurchaseDialog.lua: DBG: HudVis 1");
            fixture.Write(Celebrating);
            fixture.Buy(Kuva);
            fixture.Open("/Lotus/Language/DifferentVendor");
            fixture.Buy(Cipher);
            fixture.Open(Teshin);
            fixture.Write("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Hub/Relay/ZA.lp");
            fixture.Buy(Cipher);
            fixture.Open(Bird3);
            fixture.Buy("Types/Gameplay/NarmerSorties/ArchonCrystal" + color, OpenPack);
            CheckKeys(journal, start);
            fixture.Buy("Types/Gameplay/NarmerSorties/ArchonCrystal" + color);
        });
        CheckKeys(journal, start, "bird3/shard");
    }

    [Fact]
    public void CatulastNeedsConfirmedPurchasesAndNeverGuessesWhichTierWasBought()
    {
        const string vendor = "/Lotus/Language/TauHighMoon/HubDynamicVendorDesc";
        const string aya = "Types/Items/MiscItems/SchismKey";
        var start = WeeklyExchanges.WeekStart(DateTime.UtcNow);
        var journal = new MissionRunJournal();
        void First(PurchaseFixture log)
        {
            log.Open(Teshin);
            log.Buy(aya);
            log.Open(vendor);
            log.Preview(aya);
            log.Write(Buying);
            log.Write("Script [Info]: Dialog.lua: Dialog::SendResult(No)");
            log.Write(Celebrating);
            log.Preview(aya);
            log.Write("Script [Info]: Dialog.lua: Dialog::CreateOkCancel(description=阿耶精华 ×10, title=)");
            log.Write(Buying);
            log.Write(Celebrating);
            log.Buy(aya);
        }
        FeedLog(journal, start, false, First);
        FeedLog(journal, start, true, First);
        CheckKeys(journal, start, "catulast/aya-10");
        journal.ExchangeKeys("Local", start, out int count);
        Assert.Equal(2, count);
        FeedLog(journal, start.AddMinutes(1), false, log => { log.Open(vendor); log.Buy(aya); });
        CheckKeys(journal, start, "catulast/aya-5", "catulast/aya-10", "catulast/aya-15");
        CheckKeys(journal, start.AddDays(7));
    }

    [Fact]
    public void CatulastRecognizesHmAyaPackageTiersDirectly()
    {
        const string vendor = "/Lotus/Language/TauHighMoon/HubDynamicVendorDesc";
        var start = WeeklyExchanges.WeekStart(DateTime.UtcNow);
        var journal = new MissionRunJournal();
        FeedLog(journal, start, false, log =>
        {
            log.Open(vendor);
            log.Write("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Episodes/SmallBlackRoom.level");
            log.Write("Script [Info]: ThemedDetailedPurchaseDialog.lua: PopulateInfo->/Lotus/Types/Gameplay/TauFornax/HMAyaPackageMedium");
            log.Write(Buying);
            log.Write(Celebrating);
        });
        CheckKeys(journal, start, "catulast/aya-10");
        FeedLog(journal, start.AddMinutes(1), false, log =>
        {
            log.Open(vendor);
            log.Write("Script [Info]: ThemedDetailedPurchaseDialog.lua: PopulateInfo->/Lotus/Types/Gameplay/TauFornax/HMAyaPackageSmall");
            log.Write(Buying);
            log.Write(Celebrating);
            log.Write("Script [Info]: ThemedDetailedPurchaseDialog.lua: PopulateInfo->/Lotus/Types/Gameplay/TauFornax/HMAyaPackageLarge");
            log.Write(Buying);
            log.Write(Celebrating);
        });
        CheckKeys(journal, start, "catulast/aya-5", "catulast/aya-10", "catulast/aya-15");
    }

    [Fact]
    public void TracksPalladinoViaFastTravelEventVendorWithoutQuestLine()
    {
        DateTime start = WeeklyExchanges.WeekStart(DateTime.UtcNow);
        var journal = new MissionRunJournal();
        FeedLog(journal, start, false, fixture =>
        {
            fixture.Write("Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/HarrowQuest/ForestSteelMeridianQuestBase/DxAA.lp ]===");
            fixture.Write("Script [Info]: EventVendor.lua: EventVendor:: Setting up Vendor cameraSpot");
            fixture.Write("Script [Info]: GenericVendor.lua: DBG: HudVis 1");
            fixture.Buy(RivenPack, OpenPack);
            fixture.Buy(RivenPack, OpenPack);
            fixture.Buy(Cipher);
            fixture.Buy(Kuva);
            fixture.Buy("Upgrades/Mods/FusionBundles/CircuitSilverSteelPathFusionBundle");
        });
        CheckKeys(journal, start, "palladino/riven-1", "palladino/riven-2", "palladino/cipher", "palladino/kuva", "palladino/endo");
    }

    private static void BuyCheckedItems(PurchaseFixture fixture)
    {
        fixture.OpenPalladino();
        fixture.Buy(RivenPack, OpenPack);
        fixture.Buy(Cipher);
        fixture.Buy("Upgrades/Mods/FusionBundles/CircuitSilverSteelPathFusionBundle");
        fixture.Buy(Kuva);
        fixture.Open(Teshin);
        fixture.Buy(Cipher);
        fixture.Open(Husks);
        fixture.Buy(Kuva);
        fixture.Open(Acrithis);
        fixture.Preview(Kuva);
        fixture.Open(Bird3);
        fixture.Buy("Types/Gameplay/NarmerSorties/ArchonCrystalAmar");
    }

    private static void CheckKeys(MissionRunJournal journal, DateTime start, params string[] offers)
    {
        var actual = journal.ExchangeKeys("Local", start);
        var expected = offers.Select(offer => $"{WeeklyExchanges.WeekStart(start):yyyy-MM-dd}/{offer}");
        Assert.Equal(expected.Order(), actual.Order());
    }

    private static void FeedLog(MissionRunJournal journal, DateTime when, bool replay, Action<PurchaseFixture> feed)
    {
        using var watcher = new EeLogWatcherService("nonexistent.log") { TaskJournal = journal };
        var fixture = new PurchaseFixture(watcher, replay);
        fixture.Write($"Sys [Diag]: Current time: [UTC: {when.ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture)}]");
        fixture.Write("Sys [Info]: Logged in Local");
        feed(fixture);
    }

    private sealed class PurchaseFixture(EeLogWatcherService watcher, bool replay)
    {
        private int _tick;
        public void Write(string line) => watcher.ProcessLine($"{_tick++}.123 {line}", replay);
        public void Open(string location)
        {
            Write("Script [Info]: Conversation.lua: Conversation option selected: " + location);
            Write("Script [Info]: GenericVendor.lua: DBG: HudVis 1");
        }
        public void OpenPalladino()
        {
            Write("Script [Info]: Hub.lua: Location IronwakeHUB3");
            Write("Script [Info]: PriestQuestIronWake.lua: Harrow quest progress is 10");
            Write("Script [Info]: GenericVendor.lua: DBG: HudVis 1");
        }
        public void Preview(string item) =>
            Write("Script [Info]: ThemedDetailedPurchaseDialog.lua: PopulateInfo->/Lotus/StoreItems/" + item);
        public void Buy(string item, string result = Celebrating)
        {
            Write("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Episodes/SmallBlackRoom.level");
            Preview(item);
            Write(Buying);
            Write(result);
        }
    }
}
