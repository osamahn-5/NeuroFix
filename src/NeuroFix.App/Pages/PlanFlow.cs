using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace NeuroFix.Shell.Pages;

/// <summary>تدفق «خطة الإصلاح»: حوار الموافقة ثم التنفيذ (أو التجربة الجافة) ثم شاشة النتيجة.</summary>
internal static class PlanFlow
{
    private static bool _busy;

    public static async Task RunAsync(XamlRoot xamlRoot)
    {
        // ContentDialog واحد فقط في كل مرة؛ ضغطة ثانية أثناء فتح الحوار تُتجاهل.
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            var plan = await AppServices.Data.GetProposedPlanAsync(CancellationToken.None);
            var dialog = new FixPlanDialog(plan) { XamlRoot = xamlRoot };
            var choice = await dialog.ShowAsync();
            if (choice == ContentDialogResult.None)
            {
                return;
            }

            var dryRun = choice == ContentDialogResult.Secondary;
            var result = await AppServices.Data.ExecuteProposedPlanAsync(dryRun, CancellationToken.None);
            AppServices.Window?.ShowResult(result);
        }
        finally
        {
            _busy = false;
        }
    }
}
