namespace NeuroFix.Elevated.Tests;

public class IpcPathsTests
{
    private const string Root = @"C:\Users\user\AppData\Local\NeuroFix\ipc";

    [Theory]
    [InlineData(@"C:\Users\user\AppData\Local\NeuroFix\ipc\req-1.json")]
    [InlineData(@"c:\users\USER\appdata\local\neurofix\IPC\resp.json")]
    [InlineData(@"C:\Users\user\AppData\Local\NeuroFix\ipc\sub\..\req.json")]
    public void Path_inside_ipc_folder_allowed(string path)
    {
        Assert.True(IpcPaths.IsAllowed(path, Root));
        Assert.True(IpcPaths.IsAllowed(path, Root + @"\"));
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\drivers\etc\hosts")]
    [InlineData(@"C:\Users\user\AppData\Local\NeuroFix\ipc\..\audit.db")]
    [InlineData(@"C:\Users\user\AppData\Local\NeuroFix\ipc2\req.json")]
    [InlineData(@"C:\Users\user\AppData\Local\NeuroFix\ipcreq.json")]
    [InlineData(@"C:\Users\user\AppData\Local\NeuroFix\ipc\sub\req.json")]
    [InlineData(@"C:\Users\user\AppData\Local\NeuroFix\ipc")]
    [InlineData(@"C:\Users\user\AppData\Local\NeuroFix\ipc\")]
    [InlineData(@"C:\Users\user\AppData\Local\NeuroFix\ipc\req.json:evil")]
    [InlineData(@"\\?\C:\Users\user\AppData\Local\NeuroFix\ipc\req.json")]
    [InlineData(@"\\.\C:\Users\user\AppData\Local\NeuroFix\ipc\req.json")]
    [InlineData(@"\\server\share\NeuroFix\ipc\req.json")]
    [InlineData(@"req.json")]
    [InlineData(@"ipc\req.json")]
    [InlineData(@"C:req.json")]
    [InlineData("")]
    [InlineData("   ")]
    public void Path_outside_ipc_folder_rejected(string path)
    {
        Assert.False(IpcPaths.IsAllowed(path, Root));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"relative\ipc")]
    [InlineData("")]
    public void Unsafe_root_rejects_everything(string root)
    {
        Assert.False(IpcPaths.IsAllowed(@"C:\req.json", root));
        Assert.False(IpcPaths.IsAllowed(@"C:\Users\user\AppData\Local\NeuroFix\ipc\req.json", root));
    }

    [Fact]
    public void Default_root_is_under_local_app_data()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.Equal(Path.Combine(local, "NeuroFix", "ipc"), IpcPaths.DefaultRoot());
    }
}
