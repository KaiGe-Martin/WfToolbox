using System.Drawing;
using System.IO;
using System.Text.Json;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public class HudAbilityFingerprint
{
    public string WarframeFolderCode { get; set; } = "";
    public string WarframeName { get; set; } = "";
    /// <summary>
    /// 4 个技能槽各自的 16x16 归一化边缘梯度特征（每个槽 256 维，不受 UI 主题改色影响）
    /// </summary>
    public List<float[]> SlotDescriptors { get; set; } = new();
}

/// <summary>用 EE.log 中本人角色的控制器识别当前战甲，图像只用于手动核对。</summary>
public class WarframeDetector
{
    private readonly AppSettings _settings;
    private readonly WarframeCatalog _catalog;
    private readonly EeLogWatcherService _logWatcher;
    private readonly LocalOcrService _ocr;

    private readonly List<HudAbilityFingerprint> _hudTemplates = new();
    private readonly List<string> _diagnosticLogs = new();
    private readonly object _logLock = new();

    public WarframeInfo? CurrentWarframe { get; private set; }
    public string? CurrentWarframeLabel => CurrentWarframe?.NameEn;
    public string LastDetectionSource { get; private set; } = "尚未检测";

    public event Action? StateChanged;
    public event Action<string>? DiagnosticAdded;

    public WarframeDetector(
        AppSettings settings,
        WarframeCatalog catalog,
        EeLogWatcherService logWatcher,
        LocalOcrService ocr)
    {
        _settings = settings;
        _catalog = catalog;
        _logWatcher = logWatcher;
        _ocr = ocr;

        LoadHudTemplates();
        _logWatcher.DetectionRaised += OnLogDetection;
    }

    public IReadOnlyList<string> GetDiagnosticsSnapshot()
    {
        lock (_logLock)
        {
            return _diagnosticLogs.ToList();
        }
    }

    public IReadOnlyList<HudAbilityFingerprint> Templates => _hudTemplates;

    private void AddDiag(string message)
    {
        var entry = $"[{DateTime.Now:HH:mm:ss}] {message}";
        lock (_logLock)
        {
            _diagnosticLogs.Insert(0, entry);
            if (_diagnosticLogs.Count > 80)
                _diagnosticLogs.RemoveAt(_diagnosticLogs.Count - 1);
        }
        DiagnosticAdded?.Invoke(entry);
    }

    private void OnLogDetection(LogDetectionEvent ev)
    {
        switch (ev.Kind)
        {
            case "LocalAvatarSuit":
            {
                var wf = ev.VariantCode == null
                    ? _catalog.ResolveControllerFamily(ev.FolderCode!)
                    : _catalog.ResolveFromLogCodes(ev.FolderCode!, ev.VariantCode);
                if (wf == null) break;
                bool changed = CurrentWarframe?.VariantCode != wf.VariantCode;
                CurrentWarframe = wf;
                LastDetectionSource = ev.CustomHud == null ? "EE.log · 本人角色" : "EE.log · 本人专属 HUD";
                if (changed) AddDiag($"识别当前战甲：{wf.NameEn} · {ev.Detail}");
                StateChanged?.Invoke();
                break;
            }
            case "LocalAvatarSuitPending":
            {
                CurrentWarframe = null;
                LastDetectionSource = "等待本人角色日志";
                StateChanged?.Invoke();
                break;
            }
            case "CustomHudSuit":
            {
                if (CurrentWarframe == null)
                    AddDiag($"{ev.Detail}，等待本人角色日志");
                break;
            }
            case "LocalAvatarControllerUnknown":
                AddDiag(ev.Detail);
                break;
            case "EnteredMission":
                AddDiag(ev.Detail);
                break;
            case "EnteredSafeZone":
            case "SessionEnded":
            case "GameShutdown":
            {
                AddDiag(ev.Detail);
                StateChanged?.Invoke();
                break;
            }
        }
    }

    private void ApplyManualVerification(WarframeInfo family, string sourceLabel, string detail)
    {
        CurrentWarframe = family;
        LastDetectionSource = sourceLabel;
        AddDiag($"手动画面核对同步战甲：{family.NameEn} · {detail}");
        StateChanged?.Invoke();
    }

    internal async Task<string> CheckCurrentGameAsync()
    {
        var rect = RivenOverlayService.ReadGameRect(WhisperAlertService.ForegroundGameWindow());
        if (rect.IsEmpty)
            return "请先打开 Warframe，并让游戏画面显示在前台。";

        if (_logWatcher.IsArsenalOpen)
        {
            var title = new Rectangle(rect.Left + (int)(rect.Width * 0.03), rect.Top + (int)(rect.Height * 0.11),
                (int)(rect.Width * 0.30), (int)(rect.Height * 0.16));
            var lines = await _ocr.RecognizeRegionAsync(title);
            foreach (var line in lines)
            {
                var visible = _catalog.ResolveByDisplayOrCode(line.Text);
                if (visible != null && _catalog.ResolveControllerFamily(visible.FolderCode) is { } family)
                {
                    ApplyManualVerification(family, "手动核对 · 军械库 OCR", line.Text.Trim());
                    return $"已同步军械库战甲：{family.NameEn}。";
                }
            }
            return "未读到战甲名称，请打开军械库的战甲页面再核对。";
        }

        if (_logWatcher.CurrentScene != GameScene.InMission || _hudTemplates.Count == 0)
            return "请显示军械库战甲名称，或进入任务后使用已采集的 HUD 模板。";

        var match = MatchCurrentHud(rect, out int slots, out float similarity);
        if (match == null)
            return "右下角技能栏未匹配到已保存的模板。";
        if (_catalog.ResolveControllerFamily(match.WarframeFolderCode) is { } hudFamily)
            ApplyManualVerification(hudFamily, "手动核对 · HUD 技能栏", $"{slots}/4 槽，{similarity:P0}");
        return $"已同步技能栏战甲：{match.WarframeName}（{slots}/4 槽，{similarity:P0}）。";
    }

    /// <summary>
    /// 一键采集当前游戏画面右下角 4 个技能槽视觉边缘指纹并绑定到指定战甲
    /// </summary>
    public bool EnrollCurrentHudTemplate(WarframeInfo targetWarframe, out string message)
    {
        var winRect = RivenOverlayService.ReadGameRect(RivenOverlayService.FindGameWindow());
        if (winRect.IsEmpty)
        {
            message = "未检测到运行中的 Warframe 窗口，请先打开游戏并进入任务或幻影装置。";
            return false;
        }

        var slots = ExtractHudAbilityDescriptors(winRect);
        if (slots.Count != 4 || slots.All(s => s.All(v => v == 0)))
        {
            message = "未能提取到有效的右下角 HUD 图像特征，请确认游戏画面处于任务/幻影装置中且未最小化。";
            return false;
        }

        var fp = new HudAbilityFingerprint
        {
            WarframeFolderCode = targetWarframe.FolderCode,
            WarframeName = targetWarframe.NameEn.Replace(" Prime", "").Replace(" Umbra", "").Trim(),
            SlotDescriptors = slots
        };

        _hudTemplates.RemoveAll(t => t.WarframeFolderCode.Equals(fp.WarframeFolderCode, StringComparison.OrdinalIgnoreCase));
        _hudTemplates.Add(fp);

        Directory.CreateDirectory(AppPaths.HudTemplatesDir);
        var file = Path.Combine(AppPaths.HudTemplatesDir, $"{fp.WarframeFolderCode}.json");
        File.WriteAllText(file, JsonSerializer.Serialize(fp, new JsonSerializerOptions { WriteIndented = true }));

        AddDiag($"已保存战甲 {fp.WarframeName} ({fp.WarframeFolderCode}) 的右下角 4 技能槽 HUD 指纹模板");
        message = $"成功采集并保存 {fp.WarframeName} 的右下角 HUD 技能指纹！";
        return true;
    }

    private void LoadHudTemplates()
    {
        _hudTemplates.Clear();
        if (!Directory.Exists(AppPaths.HudTemplatesDir)) return;
        foreach (var f in Directory.GetFiles(AppPaths.HudTemplatesDir, "*.json"))
        {
            try
            {
                var fp = JsonSerializer.Deserialize<HudAbilityFingerprint>(File.ReadAllText(f));
                if (fp is { SlotDescriptors.Count: 4 })
                    _hudTemplates.Add(fp);
            }
            catch { }
        }
    }

    private HudAbilityFingerprint? MatchCurrentHud(Rectangle winRect, out int bestHits, out float bestSim)
    {
        bestHits = 0;
        bestSim = 0f;
        var liveSlots = ExtractHudAbilityDescriptors(winRect);
        if (liveSlots.Count != 4) return null;

        HudAbilityFingerprint? winner = null;
        foreach (var tpl in _hudTemplates)
        {
            int hits = 0;
            float simSum = 0f;
            for (int i = 0; i < 4; i++)
            {
                float sim = CosineSimilarity(liveSlots[i], tpl.SlotDescriptors[i]);
                if (sim >= 0.80f)
                {
                    hits++;
                    simSum += sim;
                }
            }
            // 至少命中 2 个技能槽（即使大嘴 Helminth 移植了 1 个技能，其余 3 个槽依然匹配）
            if (hits >= 2)
            {
                float avg = simSum / hits;
                if (hits > bestHits || (hits == bestHits && avg > bestSim))
                {
                    bestHits = hits;
                    bestSim = avg;
                    winner = tpl;
                }
            }
        }
        return winner;
    }

    private static List<float[]> ExtractHudAbilityDescriptors(Rectangle winRect)
    {
        // 右下角 4 技能栏标准比例矩形（适配 16:9 如 2560x1440 / 1920x1080）
        int x = winRect.Left + (int)(winRect.Width * 0.835);
        int y = winRect.Top + (int)(winRect.Height * 0.875);
        int w = Math.Max(64, (int)(winRect.Width * 0.135));
        int h = Math.Max(24, (int)(winRect.Height * 0.055));

        using var strip = LocalOcrService.CaptureScreenRegion(new Rectangle(x, y, w, h));
        var descriptors = new List<float[]>(4);
        int slotW = w / 4;
        for (int s = 0; s < 4; s++)
        {
            using var sub = new Bitmap(18, 18);
            using (var g = Graphics.FromImage(sub))
            {
                g.DrawImage(strip, new Rectangle(0, 0, 18, 18), new Rectangle(s * slotW, 0, slotW, h), GraphicsUnit.Pixel);
            }
            descriptors.Add(ComputeGradientDescriptor(sub));
        }
        return descriptors;
    }

    /// <summary>
    /// 计算 16x16 Sobel 边缘梯度幅值并 L2 归一化，免疫 UI 主题颜色改变与亮度漂移
    /// </summary>
    public static float[] ComputeGradientDescriptor(Bitmap bmp18)
    {
        float[,] lum = new float[18, 18];
        for (int y = 0; y < 18; y++)
        {
            for (int x = 0; x < 18; x++)
            {
                var c = bmp18.GetPixel(x, y);
                lum[y, x] = 0.299f * c.R + 0.587f * c.G + 0.114f * c.B;
            }
        }

        float[] vec = new float[256];
        int idx = 0;
        double normSq = 0;
        for (int y = 1; y <= 16; y++)
        {
            for (int x = 1; x <= 16; x++)
            {
                float gx = (lum[y - 1, x + 1] + 2 * lum[y, x + 1] + lum[y + 1, x + 1]) -
                           (lum[y - 1, x - 1] + 2 * lum[y, x - 1] + lum[y + 1, x - 1]);
                float gy = (lum[y + 1, x - 1] + 2 * lum[y + 1, x] + lum[y + 1, x + 1]) -
                           (lum[y - 1, x - 1] + 2 * lum[y - 1, x] + lum[y - 1, x + 1]);
                float mag = MathF.Sqrt(gx * gx + gy * gy);
                vec[idx++] = mag;
                normSq += mag * mag;
            }
        }

        float norm = (float)Math.Sqrt(normSq);
        if (norm > 1e-5f)
        {
            for (int i = 0; i < vec.Length; i++)
                vec[i] /= norm;
        }
        return vec;
    }

    public static float CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length != b.Length) return 0f;
        float dot = 0f;
        for (int i = 0; i < a.Length; i++)
            dot += a[i] * b[i];
        return dot;
    }
}
