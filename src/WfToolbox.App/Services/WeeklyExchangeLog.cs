namespace WfToolbox.App.Services;

internal sealed class WeeklyExchangeLog
{
    private enum Vendor { None, Palladino, Teshin, Acrithis, AcrithisHusks, Bird3, Catulast }

    private const string SetLevel = "RegionMgrImpl::SetLevel ";
    private const string ConnectedTo = "Sys [Info]: ===[ Game successfully connected to: ";
    private const string ConversationOption = "Script [Info]: Conversation.lua: Conversation option selected: ";
    private const string PurchaseDialog = "Script [Info]: ThemedDetailedPurchaseDialog.lua: ";
    private const string ItemPreview = PurchaseDialog + "PopulateInfo->";
    private const string DialogDescription = "Script [Info]: Dialog.lua: Dialog::CreateOkCancel(description=";
    private const string StoreItems = "/Lotus/StoreItems/";
    private const string Kuva = StoreItems + "Types/Items/MiscItems/Kuva";
    private const string Cipher = StoreItems + "Types/Items/MiscItems/RivenIdentifier";
    private const string RivenPack = StoreItems + "Types/BoosterPacks/RivenModPack";
    private const string RandomizedMods = StoreItems + "Upgrades/Mods/Randomized/Raw";
    private const string Shards = StoreItems + "Types/Gameplay/NarmerSorties/ArchonCrystal";

    private Vendor _nextVendor;
    private Vendor _vendor;
    private string? _offer;
    private bool _awaitingPurchaseResult;
    private bool _opensRivenPack;
    private bool _inIronWake;

    public void Reset()
    {
        CloseVendor();
        _inIronWake = false;
    }

    private void CloseVendor()
    {
        _nextVendor = _vendor = Vendor.None;
        ClosePurchase();
    }

    private void ClosePurchase()
    {
        _offer = null;
        _awaitingPurchaseResult = false;
        _opensRivenPack = false;
    }

    public string? Observe(string line)
    {
        int space = line.IndexOf(' ');
        var message = space > 0 && char.IsAsciiDigit(line[0]) ? line.AsSpan(space + 1) : line.AsSpan();
        if (message.StartsWith(ConnectedTo, StringComparison.Ordinal))
        {
            ChangeMap(message[ConnectedTo.Length..]);
        }
        else if (message.StartsWith("Sys [Info]: " + SetLevel, StringComparison.Ordinal) ||
            message.StartsWith("Game [Info]: " + SetLevel, StringComparison.Ordinal))
        {
            var level = message[(message.IndexOf(SetLevel, StringComparison.Ordinal) + SetLevel.Length)..].Trim();
            // Item previews open a display level without leaving the vendor.
            if (!level.SequenceEqual("/Lotus/Levels/Lore/FusionMoa.level") && !LocalAvatarLoadout.IsAuxiliaryLevel(level.ToString()))
                ChangeMap(level);
        }
        else if (message.SequenceEqual("Script [Info]: Hub.lua: Location IronwakeHUB3"))
        {
            CloseVendor();
            _inIronWake = true;
        }
        else if (message.StartsWith("Sys [Info]: Logged in ", StringComparison.Ordinal) ||
            message.StartsWith("Sys [Info]: Main Shutdown Complete", StringComparison.Ordinal))
        {
            Reset();
        }
        else if (message.StartsWith(ConversationOption, StringComparison.Ordinal))
        {
            CloseVendor();
            _nextVendor = message[ConversationOption.Length..] switch
            {
                "/Lotus/Language/TauHighMoon/HubDynamicVendorDesc" => Vendor.Catulast,
                "/Lotus/Language/Syndicates/TeshinHardModeVendor" => Vendor.Teshin,
                "/Lotus/Language/Duviri/BrowseWares" => Vendor.Acrithis,
                "/Lotus/Language/Isleweaver/DuviriMurmurPostEventBrowseWares" => Vendor.AcrithisHusks,
                "/Lotus/Language/EntratiLab/EntratiGeneral/EntratiLabVendor" => Vendor.Bird3,
                _ => Vendor.None
            };
        }
        else if (_inIronWake &&
            (message.StartsWith("Script [Info]: PriestQuestIronWake.lua: Harrow quest progress is ", StringComparison.Ordinal) ||
             message.SequenceEqual("Script [Info]: EventVendor.lua: EventVendor:: Setting up Vendor cameraSpot")))
        {
            CloseVendor();
            _nextVendor = Vendor.Palladino;
        }
        else if (message.SequenceEqual("Script [Info]: GenericVendor.lua: DBG: HudVis 1"))
        {
            _vendor = _nextVendor;
            _nextVendor = Vendor.None;
            ClosePurchase();
        }
        else if (message.SequenceEqual("Script [Info]: GenericVendor.lua: DBG: HudVis 0"))
        {
            CloseVendor();
        }
        else if (_vendor != Vendor.None)
        {
            return ObservePurchase(message);
        }

        return null;
    }

    private void ChangeMap(ReadOnlySpan<char> level)
    {
        CloseVendor();
        _inIronWake = level.StartsWith("/Lotus/Levels/HarrowQuest/ForestSteelMeridianQuestBase", StringComparison.Ordinal);
    }

    private string? ObservePurchase(ReadOnlySpan<char> message)
    {
        if (message.StartsWith(ItemPreview, StringComparison.Ordinal))
        {
            var item = message[ItemPreview.Length..];
            _opensRivenPack = item.SequenceEqual(RivenPack) ||
                (item.StartsWith(RandomizedMods, StringComparison.Ordinal) && item.EndsWith("RandomMod", StringComparison.Ordinal));
            _offer = MatchOffer(_vendor, item, _opensRivenPack);
            _awaitingPurchaseResult = false;
        }
        else if (message.StartsWith(DialogDescription, StringComparison.Ordinal))
        {
            var description = message[DialogDescription.Length..];
            _awaitingPurchaseResult = _offer != null &&
                description.StartsWith("/Lotus/Language/Menu/PurchaseInProgress,", StringComparison.Ordinal);
            if (_offer == "catulast/aya" && !_awaitingPurchaseResult)
            {
                var match = System.Text.RegularExpressions.Regex.Match(description.ToString(),
                    @"(?:阿耶精华|\bAya)\s*[×xX]\s*(5|10|15)\b|\b(5|10|15)\s*[×xX]\s*(?:阿耶精华|Aya\b)");
                if (match.Success) _offer += "-" + match.Groups[1].Value + match.Groups[2].Value;
            }
        }
        else if (message.SequenceEqual(PurchaseDialog + "DBG: HudVis 1") ||
            message.SequenceEqual(PurchaseDialog + "DBG: HudVis 0") ||
            message.SequenceEqual("Script [Info]: Dialog.lua: Dialog::SendResult(No)"))
        {
            ClosePurchase();
        }
        else if (_awaitingPurchaseResult &&
            (message.SequenceEqual("Sys [Info]: Created /Lotus/Interface/PurchaseCelebration.swf") ||
             (_opensRivenPack && message.SequenceEqual("Sys [Info]: Created /Lotus/Interface/DialogWithCards.swf"))))
        {
            var offer = _offer;
            ClosePurchase();
            return offer;
        }

        return null;
    }

    private static string? MatchOffer(Vendor vendor, ReadOnlySpan<char> item, bool riven) =>
        vendor switch
        {
            Vendor.Catulast when item.EndsWith("/HMAyaPackageSmall", StringComparison.Ordinal) => "catulast/aya-5",
            Vendor.Catulast when item.EndsWith("/HMAyaPackageMedium", StringComparison.Ordinal) => "catulast/aya-10",
            Vendor.Catulast when item.EndsWith("/HMAyaPackageLarge", StringComparison.Ordinal) => "catulast/aya-15",
            Vendor.Catulast when item.SequenceEqual(StoreItems + "Types/Items/MiscItems/SchismKey") => "catulast/aya",
            Vendor.Palladino when item.SequenceEqual(RivenPack) => "palladino/riven",
            Vendor.Palladino when item.SequenceEqual(Kuva) => "palladino/kuva",
            Vendor.Palladino when item.SequenceEqual(Cipher) => "palladino/cipher",
            Vendor.Palladino when item.SequenceEqual(StoreItems + "Upgrades/Mods/FusionBundles/CircuitSilverSteelPathFusionBundle") => "palladino/endo",
            Vendor.Teshin when item.SequenceEqual(Cipher) => "teshin/cipher",
            // The generic Kuva path is also used for evergreen stock, so it cannot identify the rotating offer.
            Vendor.Teshin when riven || IsTeshinRotationItem(item) => "teshin/rotation",
            Vendor.Acrithis when riven => "acrithis/riven",
            Vendor.Acrithis when item.SequenceEqual(StoreItems + "Types/Recipes/Components/FormaBlueprint") => "acrithis/forma",
            Vendor.Acrithis when item.SequenceEqual(Kuva) => "acrithis/kuva",
            Vendor.AcrithisHusks when item.SequenceEqual(Kuva) => "acrithis/husks-kuva",
            Vendor.Bird3 when item is Shards + "Amar" or Shards + "Boreal" or Shards + "Nira" => "bird3/shard",
            _ => null
        };

    private static bool IsTeshinRotationItem(ReadOnlySpan<char> item) => item is
        StoreItems + "Types/Recipes/Components/UmbraFormaBlueprint" or
        StoreItems + "Types/Items/MiscItems/Forma" or
        StoreItems + "Upgrades/Mods/FusionBundles/EvergreenLoginRewardFusionBundle";
}
