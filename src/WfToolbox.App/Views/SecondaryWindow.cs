using System.Windows;
using System.Windows.Input;

namespace WfToolbox.App.Views;

internal static class SecondaryWindow
{
    private static readonly DependencyProperty Accepted=DependencyProperty.RegisterAttached(
        "Accepted",typeof(bool),typeof(SecondaryWindow),new PropertyMetadata(false));

    public static void Accept(this Window window)
    {
        window.SetValue(Accepted,true);
        window.Close();
    }

    public static Task<bool> ShowSecondary(this Window window)
    {
        var owner=window.Owner ?? throw new InvalidOperationException("二级窗口需要主窗口。");
        var result=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Outside(object sender,MouseButtonEventArgs e)
        {
            e.Handled=true;
            // 卡片在抬键时打开；关闭弹窗的同一次点击不能再打开底下的卡片。
            var pressed=e.ChangedButton;
            void RemoveGuard()
            {
                owner.PreviewMouseUp-=Up;
                owner.PreviewMouseDown-=NextPress;
            }
            void Up(object sender,MouseButtonEventArgs up)
            {
                if (up.ChangedButton==pressed) { up.Handled=true; RemoveGuard(); }
            }
            void NextPress(object sender,MouseButtonEventArgs down)=>RemoveGuard();
            owner.PreviewMouseUp+=Up;
            owner.PreviewMouseDown+=NextPress;
            window.Close();
        }
        void OwnerVisibility(object sender,DependencyPropertyChangedEventArgs e)
        {
            if (!owner.IsVisible) window.Close();
        }
        void Escape(object sender,System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key==Key.Escape && !e.Handled) { e.Handled=true;window.Close(); }
        }
        bool restoreFocus=false;
        void OnClosing(object? sender,System.ComponentModel.CancelEventArgs e)
        {
            if (e.Cancel) return;
            restoreFocus=(window.IsActive || owner.IsActive)
                && owner.IsVisible
                && owner.WindowState!=WindowState.Minimized;
            if (restoreFocus) owner.Activate();
        }
        owner.PreviewMouseDown+=Outside;
        owner.IsVisibleChanged+=OwnerVisibility;
        window.KeyDown+=Escape;
        window.Closing+=OnClosing;
        window.Closed+=(_,_)=>{
            owner.PreviewMouseDown-=Outside;
            owner.IsVisibleChanged-=OwnerVisibility;
            window.KeyDown-=Escape;
            window.Closing-=OnClosing;
            if (restoreFocus && owner.IsVisible && owner.WindowState!=WindowState.Minimized && !owner.IsActive)
            {
                owner.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(()=>{
                    if (owner.IsVisible && owner.WindowState!=WindowState.Minimized) owner.Activate();
                }));
            }
            result.TrySetResult((bool)window.GetValue(Accepted));
        };
        window.Show();
        return result.Task;
    }
}
