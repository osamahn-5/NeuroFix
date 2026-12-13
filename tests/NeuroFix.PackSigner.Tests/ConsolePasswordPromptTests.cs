namespace NeuroFix.PackSigner.Tests;

public sealed class ConsolePasswordPromptTests
{
    [Fact]
    public void Environment_variable_password_is_never_used()
    {
        string? previous = Environment.GetEnvironmentVariable(ConsolePasswordPrompt.RemovedTestPasswordVariable);
        try
        {
            Environment.SetEnvironmentVariable(ConsolePasswordPrompt.RemovedTestPasswordVariable, "env-password-123");
            using var err = new StringWriter();
            var prompt = new ConsolePasswordPrompt(err, isInputRedirected: () => true);

            // بلا طرفية تفاعلية: رفض، حتى مع وجود متغير البيئة (لا باب خلفي في أي بناء).
            var ex = Assert.Throws<PackSignerException>(() => prompt.Read("prompt"));
            Assert.Equal(Messages.NeedsInteractiveConsole, ex.Message);
            Assert.DoesNotContain("env-password-123", err.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ConsolePasswordPrompt.RemovedTestPasswordVariable, previous);
        }
    }
}
