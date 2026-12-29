using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class StreamerModeTests
{
    [Fact]
    public void MaskSellerName_MasksOnlySelfWhenEnabled()
    {
        bool prev = StreamerModeState.IsEnabled;
        try
        {
            StreamerModeState.Apply(false);
            Assert.Equal("TennoDemo", StreamerModeState.MaskSellerName("TennoDemo", "TennoDemo"));

            StreamerModeState.Apply(true);
            Assert.Equal("★ 我", StreamerModeState.MaskSellerName("TennoDemo", "tennodemo"));
            Assert.Equal("★ 我", StreamerModeState.MaskSellerName("TennoDemo", "OtherWfm", "TennoDemo"));
            Assert.Equal("OtherPlayer", StreamerModeState.MaskSellerName("OtherPlayer", "TennoDemo"));
        }
        finally
        {
            StreamerModeState.Apply(prev);
        }
    }

    [Fact]
    public void MaskSyncMessage_HidesDisplayNameAndGidWhenEnabled()
    {
        bool prev = StreamerModeState.IsEnabled;
        try
        {
            string raw = "成功导入账号 TennoDemo（GID: 65f01234567890abcdef1234），共识别 600 件";
            StreamerModeState.Apply(false);
            Assert.Equal(raw, StreamerModeState.MaskSyncMessage(raw, "TennoDemo", "65f01234567890abcdef1234"));

            StreamerModeState.Apply(true);
            string masked = StreamerModeState.MaskSyncMessage(raw, "TennoDemo", "65f01234567890abcdef1234");
            Assert.DoesNotContain("TennoDemo", masked);
            Assert.DoesNotContain("65f01234567890abcdef1234", masked);
            Assert.Contains("Tenno（已隐藏）", masked);
        }
        finally
        {
            StreamerModeState.Apply(prev);
        }
    }
}
