using System.Text;

namespace NeuroFix.PackSigner.Tests;

internal sealed class FakePasswordPrompt(params string[] answers) : IPasswordPrompt
{
    private readonly Queue<string> _answers = new(answers);

    public int Calls { get; private set; }

    public char[] Read(string prompt)
    {
        Calls++;
        return _answers.Dequeue().ToCharArray();
    }
}

internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nf-signer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // تنظيف أفضل جهد
        }
    }
}

internal sealed class CliRun
{
    public CliRun(IPasswordPrompt prompt, DateTimeOffset? now = null)
    {
        Cli = new Cli(Out, Err, prompt, new FixedTime(now ?? new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero)));
    }

    public StringWriter Out { get; } = new();

    public StringWriter Err { get; } = new();

    public Cli Cli { get; }

    public int Run(params string[] args) => Cli.Run(args);
}

internal static class Packs
{
    public const string Password = "correct horse battery staple";

    public const string Valid =
        """
        {
          "format": 1,
          "version": 3,
          "createdAt": "2026-12-13T00:00:00Z",
          "minAppVersion": "0.1.0",
          "rules": [ { "id": "perf.high_cpu", "when": { "metric": "cpu", "op": ">", "value": 90 } } ],
          "recipes": [],
          "suspended": { "brickIds": [], "recipeIds": [] },
          "notes": "حزمة تجريبية"
        }
        """;

    public static byte[] ValidBytes() => new UTF8Encoding(false).GetBytes(Valid);
}
