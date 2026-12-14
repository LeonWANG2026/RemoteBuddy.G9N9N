using System.Windows;

namespace RemoteBuddy.G9N9N.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AppendLog("程序启动。");
        AppendLog("目标设备：Chromecast Voice Remote G9N9N（VID 18D1 / PID 9450）。");
        AppendLog("当前版本包含 ATVV 协议基础、IMA ADPCM 解码器和 WAV 写入组件。");
        AppendLog("蓝牙连接与 BthPort ETW 按键采集尚未接入；不会伪报设备已连接。");
    }

    private void AppendLog(string message)
    {
        LogOutput.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogOutput.ScrollToEnd();
    }
}
