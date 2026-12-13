namespace NeuroFix.PackSigner;

/// <summary>مصدر كلمة المرور. تعيد مصفوفة أحرف يمسحها المستدعي بعد الاستخدام.</summary>
internal interface IPasswordPrompt
{
    char[] Read(string prompt);
}

/// <summary>
/// يقرأ كلمة المرور من الطرفية دون إظهارها. لا تُقبل كلمة المرور معاملاً في سطر الأوامر
/// ولا من متغير بيئة أبداً (في أي بناء). الاختبارات تحقن <see cref="IPasswordPrompt"/> وهمياً
/// عبر InternalsVisibleTo، فلا يوجد أي باب خلفي في الأداة المبنية.
/// </summary>
/// <param name="error">مخرج رسائل الطلب.</param>
/// <param name="isInputRedirected">للاختبار فقط؛ الافتراضي <see cref="Console.IsInputRedirected"/>.</param>
internal sealed class ConsolePasswordPrompt(TextWriter error, Func<bool>? isInputRedirected = null) : IPasswordPrompt
{
    /// <summary>اسم متغير البيئة القديم للاختبارات — أُزيل دعمه ويُتجاهل تماماً.</summary>
    internal const string RemovedTestPasswordVariable = "NEUROFIX_SIGNER_TEST_PASSWORD";
    private const int MaxLength = 1024;

    public char[] Read(string prompt)
    {
        if ((isInputRedirected ?? (() => Console.IsInputRedirected))())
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
