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

    [Fact]
    public void Response_write_never_overwrites_existing_file()
    {
        var path = Path.Combine(Root, "resp.json");
        File.WriteAllText(path, "original");

        Assert.False(IpcFiles.TryWriteResponse(path, "{}"));
        Assert.Equal("original", File.ReadAllText(path));
    }

    [Fact]
    public void Response_write_creates_new_file()
    {
        var path = Path.Combine(Root, "resp.json");

        Assert.True(IpcFiles.TryWriteResponse(path, "{\"a\":1}"));
        Assert.Equal("{\"a\":1}", File.ReadAllText(path));
    }

    [Fact]
    public void Oversized_request_file_rejected()
    {
        var path = Path.Combine(Root, "req.json");
        File.WriteAllBytes(path, new byte[ElevationEnvelope.MaxBytes + 1]);

        Assert.Null(IpcFiles.TryReadRequest(path, out var key));
        Assert.Equal("elevated.too_large", key);
    }

    [Fact]
    public void Invalid_utf8_request_rejected()
    {
        var path = Path.Combine(Root, "req.json");
        byte[] invalid = [0x7B, 0xFF, 0xFE, 0x7D];
        File.WriteAllBytes(path, invalid);

        Assert.Null(IpcFiles.TryReadRequest(path, out var key));
        Assert.Equal("elevated.bad_request", key);
    }

    [Fact]
    public void Missing_request_rejected_as_bad_path()
    {
        Assert.Null(IpcFiles.TryReadRequest(Path.Combine(Root, "none.json"), out var key));
        Assert.Equal("elevated.bad_path", key);
    }

    [Fact]
    public void Valid_request_read()
    {
        var path = Path.Combine(Root, "req.json");
        File.WriteAllText(path, "{\"x\":\"ع\"}", new UTF8Encoding(false));

        Assert.Equal("{\"x\":\"ع\"}", IpcFiles.TryReadRequest(path, out var key));
        Assert.Null(key);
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
