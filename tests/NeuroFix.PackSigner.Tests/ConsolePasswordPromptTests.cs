namespace NeuroFix.PackSigner.Tests;

public sealed class ConsolePasswordPromptTests
{
    [Fact]
    public void Test_environment_variable_is_used_with_warning()
    {
        string? previous = Environment.GetEnvironmentVariable(ConsolePasswordPrompt.TestPasswordVariable);
        try
        {
            Environment.SetEnvironmentVariable(ConsolePasswordPrompt.TestPasswordVariable, "env-password-123");
            using var err = new StringWriter();
            char[] password = new ConsolePasswordPrompt(err).Read("prompt");
            Assert.Equal("env-password-123", new string(password));
            Assert.Contains(Messages.TestPasswordWarning, err.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ConsolePasswordPrompt.TestPasswordVariable, previous);
        }
    }
}
