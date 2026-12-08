using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace WfToolbox.App.Services;

// 程序清单要求提升权限。登录任务使用当前用户的交互令牌，桌面和托盘均在同一会话。
internal static class LoginStartup
{
    private static readonly string Exe = Path.Combine(AppContext.BaseDirectory,"WfToolbox.exe");
    private static string User => WindowsIdentity.GetCurrent().User!.Value;
    private static string Name => "WfToolbox-" + User + "-" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Exe.ToUpperInvariant())))[..10];

    private static dynamic Connect()
    {
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;
        service.Connect();
        return service;
    }

    public static bool IsEnabled()
    {
        dynamic folder=Connect().GetFolder(@"\");
        try { return (bool)folder.GetTask(Name).Enabled; }
        catch (COMException ex) when (ex.HResult==unchecked((int)0x80070002)) { return false; }
        catch (FileNotFoundException) { return false; }
    }

    public static void SetEnabled(bool enabled)
    {
        dynamic service=Connect();
        dynamic folder=service.GetFolder(@"\");
        if (!enabled) { folder.DeleteTask(Name,0); return; }
        dynamic task=service.NewTask(0);
        task.RegistrationInfo.Description="登录 Windows 时打开 WfToolbox";
        task.Principal.UserId=User;
        task.Principal.LogonType=3; // TASK_LOGON_INTERACTIVE_TOKEN
        task.Principal.RunLevel=1; // TASK_RUNLEVEL_HIGHEST，与程序清单一致
        task.Settings.ExecutionTimeLimit="PT0S";
        task.Settings.DisallowStartIfOnBatteries=false;
        task.Settings.StopIfGoingOnBatteries=false;
        task.Triggers.Create(9).UserId=User; // TASK_TRIGGER_LOGON
        dynamic action=task.Actions.Create(0);
        action.Path=Exe;
        action.WorkingDirectory=AppContext.BaseDirectory;
        folder.RegisterTaskDefinition(Name,task,6,User,null,3,null);
    }
}
