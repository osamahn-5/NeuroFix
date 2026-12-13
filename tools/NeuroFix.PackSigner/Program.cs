using NeuroFix.PackSigner;

// أداة تعمل على جهاز المطوّر فقط: توليد المفتاح وتوقيع حزم المعرفة والتحقق منها.
Console.OutputEncoding = System.Text.Encoding.UTF8;
var cli = new Cli(Console.Out, Console.Error, new ConsolePasswordPrompt(Console.Error), TimeProvider.System);
return cli.Run(args);
