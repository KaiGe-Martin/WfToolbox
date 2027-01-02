using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class BuildLibraryTests
{
    [Fact]
    public void PastePrefersOriginalPngOverTransparentClipboardBitmap()
    {
        byte[] pixels = [1, 2, 3, 255, 0, 0, 0, 0];
        var source = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 8);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var png = new MemoryStream();
        encoder.Save(png);
        var data = new System.Windows.DataObject();
        data.SetData("image/png", png, false);
        data.SetData(System.Windows.DataFormats.Bitmap, BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[8], 8));
        var result = WfToolbox.App.Views.ClipboardImage.Read(data);
        Assert.NotNull(result);
        var actual = new byte[8];
        new FormatConvertedBitmap(result, PixelFormats.Bgra32, null, 0).CopyPixels(actual, 8, 0);
        Assert.Equal(pixels, actual);
    }

    [Fact]
    public void PasteReadsRgbDibWithoutSynthesizedAlpha()
    {
        using var dib = new MemoryStream();
        using var w = new BinaryWriter(dib);
        w.Write(40); w.Write(1); w.Write(1); w.Write((ushort)1); w.Write((ushort)24);
        w.Write(0); w.Write(4); w.Write(new byte[16]);
        w.Write(new byte[]{7, 12, 80, 0});
        var data = new System.Windows.DataObject();
        data.SetData(System.Windows.DataFormats.Dib, dib, false);
        var image = WfToolbox.App.Views.ClipboardImage.Read(data);
        Assert.NotNull(image);
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(pixel, 4, 0);
        Assert.Equal(new byte[]{7, 12, 80, 255}, pixel);
    }

    [Fact]
    public void PasteCreatesIndependentBuildsAndEditsSurviveReload()
    {
        var root = Directory.CreateTempSubdirectory("wf-build-test-");
        try
        {
            var library = new BuildLibrary(root.FullName);
            var image = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 3, 2, 1, 255, 4, 5, 6, 255 }, 8);
            var first = library.Add(image);
            var second = library.Add(image);
            var updated = first with { Name = "骨骸 / 寡妇", Notes = "备注\n第二行", Riven = "+暴击几率\n-变焦" };
            library.SaveDetails(updated);

            var reloaded = new BuildLibrary(root.FullName);
            var entries = reloaded.Load(out var unreadable);
            Assert.Equal(0, unreadable);
            Assert.Equal(2, entries.Count);
            Assert.Contains(updated, entries);
            Assert.Contains(second, entries);
            Assert.NotEqual(first.Id, second.Id);
            Assert.Equal(2, reloaded.ReadImage(first.Id).PixelWidth);

            Directory.CreateDirectory(Path.Combine(root.FullName, Guid.NewGuid().ToString("N")));
            Assert.Equal(2, reloaded.Load(out unreadable).Count);
            Assert.Equal(1, unreadable);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void ManualBuildAndSeparateSheetsRoundTripWithoutReplacingScreenshots()
    {
        var root = Directory.CreateTempSubdirectory("wf-sheets-");
        try
        {
            var library = new BuildLibrary(root.FullName);
            var build = library.Add() with { Name = "整套", Notes = "备注", Riven = "+多重" };
            var first = build.Sheets.Single() with { Title = "战甲", Layout = BuildLayoutKind.Warframe, Slots = [new(0, "盲怒")] };
            var second = new BuildSheet(Guid.NewGuid(), "绑定武器", NeedsLayout: true);
            build = build.WithSheet(first) with { AdditionalSheets = [second] };
            library.SaveDetails(build);
            var restored = Assert.Single(library.Load(out int errors));
            Assert.Equal(0, errors);
            Assert.True(restored.Sheets.Last().NeedsLayout);
            Assert.False(File.Exists(library.ImagePath(build.Id)));
            var image = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[8], 8);
            library.Attach(build.Id, second.Id, image);
            Assert.Throws<IOException>(() => library.Attach(build.Id, second.Id, image));
            library.SaveDetails(restored.WithSheet(second with { Layout = BuildLayoutKind.Companion,
                NeedsLayout = false, Slots = [new(BuildSlot.MainPosition(9), "动物本能")] }));
            restored = Assert.Single(library.Load(out _));
            Assert.Equal(2, library.ReadImage(build.Id, second.Id).PixelWidth);
            Assert.False(File.Exists(library.ImagePath(build.Id)));
            Assert.Equal("盲怒", restored.Slots![0].Name);
            Assert.Equal("动物本能", restored.Sheets.Last().Slots![0].Name);
            Assert.Equal("备注", restored.Notes);
            Assert.Equal("+多重", restored.Riven);
            Assert.Equal(BuildLayoutKind.Companion, restored.Sheets.Last().Layout);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void ReplaceOnlySelectedSheetAndRestoreItsImageIfDetailsCannotBeSaved()
    {
        var root = Directory.CreateTempSubdirectory("wf-change-sheet-");
        try
        {
            var library = new BuildLibrary(root.FullName);
            BitmapSource Image(int width) => BitmapSource.Create(width, 1, 96, 96, PixelFormats.Bgra32, null, new byte[width * 4], width * 4);
            var extra = new BuildSheet(Guid.NewGuid(), "副武器", Slots: [new(0, "痉挛")]);
            var build = library.Add(Image(1)) with { Slots = [new(0, "膛线")], AdditionalSheets = [extra] };
            library.SaveDetails(build);
            library.Attach(build.Id, extra.Id, Image(2));
            var changed = build.WithSheet(extra with { Slots = [new(0, "致命洪流")] });
            var details = Path.Combine(Path.GetDirectoryName(library.ImagePath(build.Id))!, "配装.json");
            using (File.OpenRead(details))
            {
                var staged = library.StageImage(build.Id, extra.Id, Image(3));
                var failure = Record.Exception(() => library.CommitSheet(changed, extra.Id, staged));
                Assert.True(failure is IOException or UnauthorizedAccessException);
            }
            Assert.Equal(2, library.ReadImage(build.Id, extra.Id).PixelWidth);
            Assert.Equal("痉挛", library.Load(out _).Single().Sheets.Last().Slots![0].Name);
            library.CommitSheet(changed, extra.Id, library.StageImage(build.Id, extra.Id, Image(3)));
            Assert.Equal(3, library.ReadImage(build.Id, extra.Id).PixelWidth);
            Assert.Equal(1, library.ReadImage(build.Id).PixelWidth);
            var saved = Assert.Single(library.Load(out _));
            Assert.Equal("膛线", saved.Slots![0].Name);
            Assert.Equal("致命洪流", saved.Sheets.Last().Slots![0].Name);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void DuplicateCopiesAllSheetsAndImagesWithIndependentIdsAndNoFavorite()
    {
        var dir = Directory.CreateTempSubdirectory("wf-copy-");
        try
        {
            var library = new BuildLibrary(dir.FullName);
            var image = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[8], 8);
            var extra = new BuildSheet(Guid.NewGuid(), "副手", BuildLayoutKind.Weapon, [new(0, "痉挛")]);
            var source = library.Add(image) with { Name = "战甲", Pinned = true, Notes = "说明", Riven = "紫卡",
                Slots = [new(0, "盲怒")], AdditionalSheets = [extra, new BuildSheet(Guid.NewGuid())] };
            library.SaveDetails(source);
            library.Attach(source.Id, extra.Id, image);
            var copy = library.Duplicate(source);
            Assert.False(copy.Pinned);
            Assert.Empty(copy.Sheets.Select(s => s.Id).Intersect(source.Sheets.Select(s => s.Id)));
            Assert.Equal(3, copy.Sheets.Count());
            Assert.Equal(source.Notes, copy.Notes);
            Assert.Equal(source.Riven, copy.Riven);
            Assert.Equal(extra.Slots, copy.AdditionalSheets![0].Slots);
            Assert.Equal(extra.Layout, copy.AdditionalSheets[0].Layout);
            library.Delete(source.Id);
            Assert.Equal(copy.Id, library.Load(out _).Single().Id);
            Assert.Equal(2, library.ReadImage(copy.Id).PixelWidth);
            Assert.Equal(2, library.ReadImage(copy.Id, copy.AdditionalSheets[0].Id).PixelWidth);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void AmbiguousCroppedLayoutRequiresUserChoice()
    {
        Assert.Null(BuildLayoutReader.InferLayout(null, [new(0, "盲怒"), new(1, "膛线")]));
        Assert.Equal(BuildLayoutKind.Warframe, BuildLayoutReader.InferLayout(null, [new(0, "盲怒")]));
    }

    [Fact]
    public void PinSlotsAndDeleteRoundTripAlongsideLegacyBuild()
    {
        var root = Directory.CreateTempSubdirectory("wf-build-slots-");
        try
        {
            var library = new BuildLibrary(root.FullName);
            var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
            var first = library.Add(image);
            var legacy = library.Add(image);
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(library.ImagePath(legacy.Id))!, "配装.json"),
                System.Text.Json.JsonSerializer.Serialize(new { legacy.Id, legacy.Created, Name = "旧配装", legacy.Notes, legacy.Riven }));
            var slots = BuildSlot.Empty();
            slots[0] = slots[0] with { Name = "膛线", Socket = "通用" };
            slots[10] = slots[10] with { Name = "主要·无情" };
            library.SaveDetails(first with { Pinned = true, Slots = slots });

            var restored = library.Load(out var errors);
            Assert.Equal(0, errors);
            Assert.Equal(first.Id, restored[0].Id);
            Assert.Equal(slots, restored[0].Slots);
            Assert.Null(restored[1].Slots);
            Assert.Equal("旧配装", restored[1].Name);
            Assert.Contains("卡 V", slots[0].Detail);
            Assert.Contains("槽 通用", slots[0].Detail);
            Assert.Contains("+165%", slots[0].Effect);
            library.SaveFavorites([first.Id, legacy.Id]);
            library.Delete(first.Id);
            Assert.Equal(legacy.Id, Assert.Single(library.Load(out _)).Id);
            Assert.False(Directory.Exists(Path.Combine(root.FullName, first.Id.ToString("N"))));
            Assert.False(Directory.Exists(Path.Combine(root.FullName, ".回收")));
            Assert.Equal(new[] { legacy.Id }, System.Text.Json.JsonSerializer.Deserialize<Guid[]>(
                File.ReadAllText(Path.Combine(root.FullName, "收藏顺序.json"))));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void SupplementRetainsManualSlotsAndInfersDiscountOnlyForMatchingPolarity()
    {
        var previous = new BuildSlot(2, "膛线", Socket: "通用");
        var read = new BuildSlot(2, "膛线", Socket: "匹配", Rank: 10, ObservedCost: 7);
        var merged = previous.FillMissingDetails(read);
        Assert.Equal("通用", merged.Socket);
        Assert.Equal(10, merged.Rank);
        Assert.Equal("7", merged.CapacityLabel);
        Assert.Equal("14", (merged with { Socket = "无" }).CapacityLabel);
        Assert.Null(previous.FillMissingDetails(read with { Name = "其他" }).Rank);
        Assert.True((merged with { Socket = "D" }).Conflicts);
        Assert.Equal(10, merged.Lamps.Count(l => l));
        Assert.NotNull(merged.Native.Icon);
        Assert.Empty(previous.Lamps);
    }

    [Fact]
    public void FavoriteOrderMigratesLegacyPinsAndSurvivesMetadataEdits()
    {
        var root = Directory.CreateTempSubdirectory("wf-favorite-order-");
        try
        {
            var library = new BuildLibrary(root.FullName);
            var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
            var old = library.Add(image) with { Pinned = true, Created = DateTimeOffset.UnixEpoch };
            var newer = library.Add(image) with { Pinned = true };
            var third = library.Add(image);
            library.SaveDetails(old);
            library.SaveDetails(newer);
            Assert.Equal(new[] { newer.Id, old.Id }, library.Load(out _).Where(b => b.Pinned).Select(b => b.Id));
            library.SaveFavorites([third.Id, old.Id]);
            library.SaveDetails(old with { Name = "改名后", Pinned = false });
            var rows = new BuildLibrary(root.FullName).Load(out _);
            Assert.Equal(new[] { third.Id, old.Id, newer.Id }, rows.Select(b => b.Id));
            Assert.True(rows[1].Pinned);
            Assert.Equal("改名后", rows[1].Name);
            Assert.False(rows[2].Pinned);
            library.SaveFavorites([]);
            Assert.All(library.Load(out _), b => Assert.False(b.Pinned));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void WikiUsesExactTitleOnlyForTheArticleLink()
    {
        var entry = new DropCodexService().Search("骨骸").First(e => e.NameEn == "Bonewidow");
        Assert.Equal("/wiki/骨骸寡妇", Uri.UnescapeDataString(new Uri(DropCodexService.WikiUrl(entry.NameZh, true)).AbsolutePath));
        Assert.Equal("?search=骨骸", Uri.UnescapeDataString(new Uri(DropCodexService.WikiUrl("骨骸", false)).Query));
    }
    [Theory]
    [InlineData("无等级棱晶·安格斯壮4", BuildLayoutKind.Weapon)]
    [InlineData("UNRANKED PRISMA ANGSTRUM 4", BuildLayoutKind.Weapon)]
    [InlineData("棱晶·安格斯壮 [30] 4", BuildLayoutKind.Weapon)]
    [InlineData("无等级铁甲利爪2", BuildLayoutKind.CompanionWeapon)]
    [InlineData("/VALKYR PRIME之爪 [30]10", BuildLayoutKind.Melee)]
    [InlineData("显赫刀剑 [30]", BuildLayoutKind.Melee)]
    [InlineData("调节者 Prime [30]", BuildLayoutKind.Weapon)]
    [InlineData("Sevagoth Prime 的幽影 [30]", BuildLayoutKind.Warframe)]
    [InlineData("薇娜丽 Prime 利爪 [30]", BuildLayoutKind.CompanionWeapon)]
    [InlineData("坏小孩 [30]", BuildLayoutKind.KDrive)]
    [InlineData("升级:逐枭 等级 30", BuildLayoutKind.Weapon)]
    [InlineData("无等级棱晶·安格斯壮其他内容", null)]
    public void LayoutDetectionRecognizesUnrankedTitlesWithFormaCounters(string title, BuildLayoutKind? expected)
    {
        Assert.Equal(expected, BuildLayoutReader.DetectLayoutFromTitle(title));
    }

    [Fact]
    public void CatalogMatchesExaltedStancesAndTrimsStrayDrainDigits()
    {
        var stance = BuildModCatalog.Find("狂化爆发");
        Assert.NotNull(stance);
        Assert.Equal("STANCE", stance.Type);

        var matched = BuildModCatalog.Match("5 霰弹弹幕", m => m.Type is not ("ARCANE" or "AURA" or "STANCE"), out bool review);
        Assert.NotNull(matched);
        Assert.Equal("霰弹弹幕", matched.Name);
        Assert.False(review);

        Assert.Equal(BuildLayoutKind.Companion, BuildLayoutReader.InferLayout(null, [new(12, "链接蓄能")]));
        Assert.Equal(BuildLayoutKind.Necramech, BuildLayoutReader.InferLayout(null, [new(0, "殁世机甲 生命力"), new(14, "殁世机甲 延伸")]));
        Assert.Equal(BuildLayoutKind.Weapon, BuildLayoutReader.InferLayout(null, [new(0, "黄蜂螫刺"), new(10, "和平·电闪")]));
    }

    [Fact]
    public void OcrRuntimeEnvironmentReportsMissingVcRedistDllsAccurately()
    {
        Assert.Empty(OcrRuntimeEnvironment.FindMissingRuntimeDlls(_ => true));
        var missing = OcrRuntimeEnvironment.FindMissingRuntimeDlls(dll => dll == "vcruntime140.dll");
        Assert.Equal(["vcruntime140_1.dll", "msvcp140.dll", "msvcp140_1.dll"], missing);
        Assert.StartsWith("https://learn.microsoft.com/", OcrRuntimeEnvironment.VcRedistUrl);
    }

    [Fact]
    public void LargerBuildGridsKeepOriginalSpecialSlotPositions()
    {
        var legacy = BuildSlot.Complete([new BuildSlot(8, "钢铁充能"), new BuildSlot(10, "赋能·速攻")]);
        Assert.Equal("钢铁充能", legacy[8].Name);
        Assert.True(legacy[10].IsArcane);
        Assert.False(legacy[12].IsArcane);
        Assert.True(legacy[12].IsMain);

        var companion = BuildLayout.Find(BuildLayoutKind.Companion)!;
        Assert.Equal(5, companion.Columns);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 12, 13 }, companion.MainSlots.Select(spot => spot.Position));
        var mech = BuildLayout.Find(BuildLayoutKind.Necramech)!;
        Assert.Equal(new[] { 12, 13, 14, 15 }, mech.MainSlots.Skip(8).Select(spot => spot.Position));

        var warframe = BuildLayout.Find(BuildLayoutKind.Warframe)!;
        Assert.Equal(new[] { (1277, 350), (1604, 350) }, warframe.Extras.Take(2).Select(spot => (spot.X, spot.Y)));
        Assert.Equal(449, BuildLayout.Find(BuildLayoutKind.Weapon)!.MainSlots.First().Y);
        Assert.Equal(950, Assert.Single(BuildLayout.Find(BuildLayoutKind.Railjack)!.Extras).X);
    }

    [Fact]
    public void BuildImageReaderLocatesMixedBlueAndArchonWarmDotGrids()
    {
        using var bmp = new System.Drawing.Bitmap(1015, 379);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.FromArgb(18, 20, 26));
            using var blue = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(190, 240, 255));
            using var warm = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 218, 158));
            int[] xs = [102, 304, 508, 712];
            // 上排：1 张普通蓝点卡 + 3 张红色执刑官暖金点卡
            for (int c = 0; c < 4; c++)
                g.FillRectangle(c == 0 ? blue : warm, xs[c] - 32, 231, 64, 5);
            // 下排：3 张普通蓝点卡 + 1 张红色执刑官暖金点卡
            for (int c = 0; c < 4; c++)
                g.FillRectangle(c < 3 ? blue : warm, xs[c] - 32, 356, 64, 5);
        }

        var locate = typeof(BuildImageReader).GetMethod("Locate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var grid = locate.Invoke(null, [bmp]);
        Assert.NotNull(grid);
        var gt = grid!.GetType();
        double firstX = (double)gt.GetProperty("FirstX")!.GetValue(grid)!;
        double firstY = (double)gt.GetProperty("FirstY")!.GetValue(grid)!;
        double stepX = (double)gt.GetProperty("StepX")!.GetValue(grid)!;
        double stepY = (double)gt.GetProperty("StepY")!.GetValue(grid)!;
        Assert.InRange(firstX, 90, 115);
        Assert.InRange(firstY, 226, 238);
        Assert.InRange(stepX, 195, 212);
        Assert.InRange(stepY, 118, 132);
    }

    [Fact]
    public void CatalogIncludesRailjackFixesPressurePointAndNormalizesPrimeAndTomeOcr()
    {
        var matrix = BuildModCatalog.Find("铁甲矩阵");
        Assert.NotNull(matrix);
        Assert.Equal("AURA", matrix.Type);

        var cannon = BuildModCatalog.Find("前装光能炮");
        Assert.NotNull(cannon);
        Assert.Equal("RAILJACK", cannon.Type);

        var pressure = BuildModCatalog.Find("压迫点");
        Assert.NotNull(pressure);
        Assert.Equal(4, pressure.BaseDrain);
        Assert.Equal(5, pressure.MaxRank);
        Assert.Contains("+120%", pressure.Stats);

        Func<BuildMod, bool> mainAllowed = m => m.Type is not ("ARCANE" or "AURA" or "STANCE");
        var prime = BuildModCatalog.Match("川流不息 Prlme", mainAllowed, out bool primeReview);
        Assert.Equal("川流不息 Prime", prime?.Name);
        Assert.False(primeReview);

        var canticle = BuildModCatalog.Match("10hk 颂歌", mainAllowed, out bool canticleReview);
        Assert.Equal("Lohk 颂歌", canticle?.Name);
        Assert.False(canticleReview);

        var invocation = BuildModCatalog.Match("Vorne 神祈", mainAllowed, out bool invReview);
        Assert.Equal("Vome 神祈", invocation?.Name);
        Assert.False(invReview);

        var shortCard = BuildModCatalog.Match("V膛线", mainAllowed, out bool shortReview);
        Assert.Equal("膛线", shortCard?.Name);
        Assert.False(shortReview);
    }

    [Fact]
    public void LayoutDetectionCoversBeastClawsSentinelWeaponsRailjackAndRawRivenCleaning()
    {
        Assert.Equal(BuildLayoutKind.CompanionWeapon, BuildLayoutReader.DetectLayoutFromTitle("笑面利爪 [30]"));
        Assert.Equal(BuildLayoutKind.CompanionWeapon, BuildLayoutReader.DetectLayoutFromTitle("冰淞 PRIME [30]"));
        Assert.Equal(BuildLayoutKind.Railjack, BuildLayoutReader.InferLayout(null, [new(0, "前装光能炮"), new(8, "铁甲矩阵")]));

        Assert.Equal("信条·典客Cali-critatox", BuildImageReader.CleanRawCardText("18-信条·典客Cali-critatox"));
        Assert.Equal("冰松 Visi-satitox", BuildImageReader.CleanRawCardText("9Y 冰松 Visi-satitox"));
        Assert.Equal("", BuildImageReader.CleanRawCardText("Le"));
    }

    [Fact]
    public void BuildImageReaderIgnoresRightArcaneOrbAndAuraRowWhenLocatingPartialGrid()
    {
        using var bmp = new System.Drawing.Bitmap(1015, 380);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.FromArgb(18, 20, 26));
            using var blue = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(190, 240, 255));
            using var warm = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 218, 158));
            int[] xs = [104, 306, 508, 710];
            // 顶部光环 + 特殊功能（列 1、2）
            g.FillRectangle(blue, xs[1] - 28, 104, 56, 5);
            g.FillRectangle(blue, xs[2] - 28, 104, 56, 5);
            // 主槽第 1 排：前 3 张蓝点 + 第 4 张 0 级卡（无点）
            for (int c = 0; c < 3; c++) g.FillRectangle(blue, xs[c] - 32, 230, 64, 5);
            // 主槽第 2 排：1 张暖金执刑官 + 2 张蓝点 + 第 4 张 0 级卡（无点）
            g.FillRectangle(warm, xs[0] - 32, 354, 64, 5);
            g.FillRectangle(blue, xs[1] - 32, 354, 64, 5);
            g.FillRectangle(blue, xs[2] - 32, 354, 64, 5);
            // 右侧赋能大蓝球（恰好落在列 4，用于回归防右移 1 列）
            g.FillEllipse(blue, 892, 215, 42, 42);
        }

        var locate = typeof(BuildImageReader).GetMethod("Locate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var grid = locate.Invoke(null, [bmp]);
        Assert.NotNull(grid);
        var gt = grid!.GetType();
        double firstX = (double)gt.GetProperty("FirstX")!.GetValue(grid)!;
        double firstY = (double)gt.GetProperty("FirstY")!.GetValue(grid)!;
        double stepX = (double)gt.GetProperty("StepX")!.GetValue(grid)!;
        double stepY = (double)gt.GetProperty("StepY")!.GetValue(grid)!;
        Assert.InRange(firstX, 92, 118);
        Assert.InRange(firstY, 224, 236);
        Assert.InRange(stepX, 194, 210);
        Assert.InRange(stepY, 118, 130);
    }

    [Fact]
    public void OverlayCloseButtonDoesNotOverlapAnySlotPillAcrossAllTwelveLayouts()
    {
        const int closeW = 116, closeH = 42, pillW = 196, pillH = 40, pad = 16;
        foreach (var layout in BuildLayout.All)
        {
            var (bx, by) = layout.CloseButtonOrigin;
            int bRight = bx + closeW, bBottom = by + closeH;
            foreach (var slot in layout.Slots)
            {
                bool isArcane = slot.Position is 10 or 11;
                int dist = isArcane ? 54 : 82;
                int pLeft = slot.X - pillW / 2, pRight = pLeft + pillW;
                int pTop = slot.Y - dist - pillH, pBottom = pTop + pillH;
                bool overlapsPill = !(bRight + pad <= pLeft || pRight + pad <= bx || bBottom + pad <= pTop || pBottom + pad <= by);
                Assert.False(overlapsPill, $"{layout.Kind} 的关闭配装按钮 ({bx},{by}) 与槽位 {slot.Label} 提示条重叠");
                if (!isArcane)
                {
                    int cLeft = slot.X - 150, cRight = slot.X + 150, cTop = slot.Y - 76, cBottom = slot.Y + 76;
                    bool overlapsCard = !(bRight + pad <= cLeft || cRight + pad <= bx || bBottom + pad <= cTop || cBottom + pad <= by);
                    Assert.False(overlapsCard, $"{layout.Kind} 的关闭配装按钮 ({bx},{by}) 与槽位 {slot.Label} 卡面重叠");
                }
            }
        }
    }
}
