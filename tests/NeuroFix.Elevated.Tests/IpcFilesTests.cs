using System.Text;
using NeuroFix.Core.Execution;

namespace NeuroFix.Elevated.Tests;

public sealed class IpcFilesTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "neurofix-ipc-tests-" + Guid.NewGuid().ToString("N"));

    public IpcFilesTests()
    {
        Directory.CreateDirectory(Path.Combine(_base, "NeuroFix", "ipc"));
    }

    private string Root => Path.Combine(_base, "NeuroFix", "ipc");

    public void Dispose()
    {
        if (Directory.Exists(_base))
        {
            Directory.Delete(_base, recursive: true);
        }
    }

    private const string ReqName = "0123456789abcdef0123456789abcdef.req.json";
    private const string RespName = "0123456789abcdef0123456789abcdef.resp.json";

    private IpcDirectory Open() => Assert.IsType<IpcDirectory>(IpcDirectory.TryOpen(Root, _base));

    [Fact]
    public void Response_write_never_overwrites_existing_file()
    {
        var path = Path.Combine(Root, RespName);
        File.WriteAllText(path, "original");

        using var ipc = Open();
        Assert.False(ipc.TryWriteResponse(RespName, "{}"));
        Assert.Equal("original", File.ReadAllText(path));
    }

    [Fact]
    public void Response_write_creates_new_file()
    {
        using var ipc = Open();
        Assert.True(ipc.TryWriteResponse(RespName, "{\"a\":1}"));
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(Root, RespName)));
    }

    [Fact]
    public void Response_write_does_not_follow_symlink_with_same_name()
    {
        var victim = Path.Combine(_base, "victim.txt");
        File.WriteAllText(victim, "keep");
        try
        {
            File.CreateSymbolicLink(Path.Combine(Root, RespName), victim);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return; // لا صلاحية لإنشاء روابط في هذه البيئة.
        }

        using var ipc = Open();
        Assert.False(ipc.TryWriteResponse(RespName, "{}"));
        Assert.Equal("keep", File.ReadAllText(victim));
    }

    [Fact]
    public void Oversized_request_file_rejected()
    {
        File.WriteAllBytes(Path.Combine(Root, ReqName), new byte[ElevationEnvelope.MaxBytes + 1]);

        using var ipc = Open();
        Assert.Null(ipc.TryReadRequest(ReqName, out var key));
        Assert.Equal("elevated.too_large", key);
    }

    [Fact]
    public void Invalid_utf8_request_rejected()
    {
        byte[] invalid = [0x7B, 0xFF, 0xFE, 0x7D];
        File.WriteAllBytes(Path.Combine(Root, ReqName), invalid);

        using var ipc = Open();
        Assert.Null(ipc.TryReadRequest(ReqName, out var key));
        Assert.Equal("elevated.bad_request", key);
    }

    [Fact]
    public void Missing_request_rejected_as_bad_path()
    {
        using var ipc = Open();
        Assert.Null(ipc.TryReadRequest(ReqName, out var key));
        Assert.Equal("elevated.bad_path", key);
    }

    [Fact]
    public void Valid_request_read()
    {
        File.WriteAllText(Path.Combine(Root, ReqName), "{\"x\":\"ع\"}", new UTF8Encoding(false));

        using var ipc = Open();
        Assert.Equal("{\"x\":\"ع\"}", ipc.TryReadRequest(ReqName, out var key));
        Assert.Null(key);
    }

    [Theory]
    [InlineData(@"..\secret.json")]
    [InlineData(@"sub\req.json")]
    [InlineData("req.json:stream")]
    [InlineData("..")]
    [InlineData("req.json.")]
    [InlineData("")]
    public void Non_simple_file_names_rejected(string name)
    {
        File.WriteAllText(Path.Combine(_base, "secret.json"), "{}");

        using var ipc = Open();
        Assert.Null(ipc.TryReadRequest(name, out var key));
        Assert.Equal("elevated.bad_path", key);
        Assert.False(ipc.TryWriteResponse(name, "{}"));
    }

    [Fact]
    public void Request_that_is_a_symlink_is_rejected()
    {
        var outside = Path.Combine(_base, "outside.json");
        File.WriteAllText(outside, "{}");
        try
        {
            File.CreateSymbolicLink(Path.Combine(Root, ReqName), outside);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }

        using var ipc = Open();
        Assert.Null(ipc.TryReadRequest(ReqName, out var key));
        Assert.Equal("elevated.bad_path", key);
    }

    [Fact]
    public void Ipc_folder_cannot_be_swapped_while_helper_holds_it()
    {
        // سيناريو TOCTOU: بعد الفحص يحاول برنامج خبيث نقل المجلد ووضع junction مكانه.
        using var ipc = Open();
        var moved = Path.Combine(_base, "NeuroFix", "moved");

        var ex = Record.Exception(() => Directory.Move(Root, moved));

        Assert.True(ex is IOException or UnauthorizedAccessException, ex?.GetType().Name ?? "no exception");
        Assert.True(Directory.Exists(Root));
    }

    [Fact]
    public void Open_rejects_symlinked_ipc_root()
    {
        var target = Path.Combine(_base, "target");
        Directory.CreateDirectory(target);
        var linkRoot = Path.Combine(_base, "NeuroFix", "ipc-link");
        try
        {
            Directory.CreateSymbolicLink(linkRoot, target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }

        Assert.Null(IpcDirectory.TryOpen(linkRoot, _base));
    }

    [Fact]
    public void Open_rejects_root_outside_base()
    {
        Assert.Null(IpcDirectory.TryOpen(Root, Path.Combine(_base, "other")));
    }

    [Fact]
    public void Root_chain_without_links_is_safe()
    {
        Assert.True(IpcFiles.RootIsSafe(Root, _base));
    }

    [Fact]
    public void Root_outside_trusted_base_is_unsafe()
    {
        Assert.False(IpcFiles.RootIsSafe(Root, Path.Combine(_base, "other")));
        Assert.False(IpcFiles.RootIsSafe(Path.Combine(_base, "NeuroFix", "missing"), _base));
    }

    [Fact]
    public void Root_through_junction_is_unsafe()
    {
        // junction عبر mklink غير متاح دون تشغيل أوامر؛ نستخدم رابطاً رمزياً للمجلد إن سمح النظام بذلك.
        var target = Path.Combine(_base, "target");
        Directory.CreateDirectory(Path.Combine(target, "ipc"));
        var link = Path.Combine(_base, "Linked");
        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return; // لا صلاحية لإنشاء روابط في هذه البيئة؛ لا يمكن التحقق هنا.
        }

        Assert.False(IpcFiles.RootIsSafe(Path.Combine(link, "ipc"), _base));
    }
}
