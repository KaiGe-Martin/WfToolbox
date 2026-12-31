using System.IO;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class WarframeApiHelperTests
{
    [Theory]
    [InlineData("<html>error</html>")]
    [InlineData("[]")]
    [InlineData("{\"error\":\"busy\"}")]
    public void ErrorResponsesAreNotAcceptedAsInventory(string body) =>
        Assert.Throws<InvalidDataException>(() => WarframeApiHelper.ValidateInventory(body));

    // 替身与真实组件一样：结果写入工作目录，结尾 pause 等待按键
    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "未检测到游戏")]
    [InlineData(3, "未找到登录信息")]
    public async Task RunsHelperWithoutKeypressAndCleansWorkingDirectory(int exitCode, string? error)
    {
        var dir = Directory.CreateTempSubdirectory("wf-helper-");
        try
        {
            var stub = Path.Combine(dir.FullName, "helper.cmd");
            File.WriteAllText(stub, "@echo off\r\ncd > \"%~dp0cwd.txt\"\r\n" +
                "echo {\"PremiumCredits\":42,\"MiscItems\":[]}> inventory.json\r\n" +
                $"pause > nul\r\nexit /b {exitCode}\r\n");
            Assert.Null(WarframeApiHelper.OpenVerified(stub)); // 哈希不符的文件不会被当作组件

            var run = WarframeApiHelper.RunAsync(stub, CancellationToken.None);
            if (error == null) Assert.Contains("42", await run);
            else Assert.Contains(error, (await Assert.ThrowsAsync<InvalidOperationException>(() => run)).Message);
            Assert.False(Directory.Exists(File.ReadAllText(Path.Combine(dir.FullName, "cwd.txt")).Trim()));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task HelperIsDefaultReportsStepsIgnoresRepeatsAndKeepsInventoryOnFailure()
    {
        var dir = Directory.CreateTempSubdirectory("wf-direct-sync-");
        try
        {
            var settings = AppSettings.CreateDefault();
            Assert.False(settings.UseAlecaFrame);
            settings.InventorySyncEnabled = true;
            settings.AlecaLastDataPath = Path.Combine(dir.FullName, "lastData.dat");
            File.WriteAllText(settings.AlecaLastDataPath, "{\"PremiumCredits\":99}" + new string(' ', 300));

            var reply = new TaskCompletionSource<string>();
            int fetches = 0;
            using var service = new LocalInventoryService(settings, new MarketService(),
                new AccountMasteryService(settings), Path.Combine(dir.FullName, "cache.dat"),
                _ => throw new InvalidOperationException("不应启动 AlecaFrame"), () => false,
                (report, _) => { fetches++; report("2/3 读取库存"); return reply.Task; });
            string? failure = null;
            service.DirectSyncFailed += message => failure = message;

            service.StartBackgroundMonitor();
            service.OnPollTick();
            Assert.False(service.HasSnapshot);

            Assert.True(service.RequestManualSync().Started);
            await WaitUntil(() => service.SyncStateText == "2/3 读取库存");
            Assert.True(service.RequestManualSync().Started);
            Assert.Equal(1, fetches);
            reply.SetResult("{\"PremiumCredits\":42,\"MiscItems\":[]}");
            await WaitUntil(() => !service.IsWaitingForLanding);
            Assert.Equal(1, fetches);
            Assert.Equal(42, service.Platinum);

            reply = new TaskCompletionSource<string>();
            service.RequestManualSync();
            reply.SetException(new InvalidOperationException("游戏未启动"));
            await WaitUntil(() => failure != null);
            Assert.Contains("游戏未启动", failure);
            Assert.False(service.IsWaitingForLanding);
            Assert.Equal(42, service.Platinum);

            // 同步途中切到备选来源：旧结果作废，并恢复监听本地文件
            reply = new TaskCompletionSource<string>();
            service.RequestManualSync();
            File.SetLastWriteTimeUtc(settings.AlecaLastDataPath, DateTime.UtcNow.AddMinutes(1));
            service.SetUseAlecaFrame(true);
            reply.SetResult("{\"PremiumCredits\":7,\"MiscItems\":[]}");
            await Task.Delay(100);
            Assert.Equal(99, service.Platinum);
        }
        finally { dir.Delete(recursive: true); }
    }

    private static async Task WaitUntil(Func<bool> done)
    {
        for (int i = 0; i < 100 && !done(); i++) await Task.Delay(50);
        Assert.True(done());
    }
}
