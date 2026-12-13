namespace NeuroFix.PackSigner;

/// <summary>مصدر كلمة المرور. تعيد مصفوفة أحرف يمسحها المستدعي بعد الاستخدام.</summary>
internal interface IPasswordPrompt
{
    char[] Read(string prompt);
}

/// <summary>
/// يقرأ كلمة المرور من الطرفية دون إظهارها. لا تُقبل كلمة المرور معاملاً في سطر الأوامر أبداً.
/// للاختبارات الآلية فقط: متغير البيئة NEUROFIX_SIGNER_TEST_PASSWORD.
/// </summary>
internal sealed class ConsolePasswordPrompt(TextWriter error) : IPasswordPrompt
{
    public const string TestPasswordVariable = "NEUROFIX_SIGNER_TEST_PASSWORD";
    private const int MaxLength = 1024;

    public char[] Read(string prompt)
    {
        string? testPassword = Environment.GetEnvironmentVariable(TestPasswordVariable);
        if (!string.IsNullOrEmpty(testPassword))
        {
            error.WriteLine(Messages.TestPasswordWarning);
            return testPassword.ToCharArray();
        }

        if (Console.IsInputRedirected)
        {
            throw new PackSignerException(Messages.NeedsInteractiveConsole);
        }

        error.Write(prompt);
        char[] buffer = new char[MaxLength];
        int length = 0;
        try
        {
            while (true)
            {
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Enter)
                {
                    break;
                }

                if (key.Key == ConsoleKey.Backspace)
                {
                    if (length > 0)
                    {
                        buffer[--length] = '\0';
                    }

                    continue;
                }

                if (!char.IsControl(key.KeyChar) && length < MaxLength)
                {
                    buffer[length++] = key.KeyChar;
                }
            }

            error.WriteLine();
            return buffer[..length];
        }
        finally
        {
            Array.Clear(buffer);
        }
    }
}
