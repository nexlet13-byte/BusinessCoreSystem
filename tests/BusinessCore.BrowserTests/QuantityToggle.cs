using Microsoft.Playwright;

namespace BusinessCore.BrowserTests;

/// <summary>数量の表示を切り替えるスイッチ（quantity-toggle.js）の操作。</summary>
internal static class QuantityToggle
{
    /// <summary>
    /// スイッチを入れる／切るとともに、選んだ表示が保存されるのを待つ（保存の前に画面を読み直さない）。
    /// 保存されなかったときは、スイッチの状態・保存された値・ブラウザのエラーをメッセージに出す。
    /// </summary>
    /// <param name="page">画面。</param>
    /// <param name="on">基準単位で表示するなら true。</param>
    /// <returns>待ち。</returns>
    public static async Task SetAsync(IPage page, bool on)
    {
        var messages = new List<string>();
        void OnError(object? sender, string message) => messages.Add("pageerror: " + message);
        void OnConsole(object? sender, IConsoleMessage message) => messages.Add($"console.{message.Type}: {message.Text}");
        page.PageError += OnError;
        page.Console += OnConsole;
        try
        {
            var toggle = page.Locator("#qtyBaseToggle");
            await toggle.SetCheckedAsync(on);
            try
            {
                await page.WaitForFunctionAsync("expected => localStorage.getItem('quantityInBase') === expected", on ? "1" : "0");
            }
            catch (TimeoutException)
            {
                var saved = await page.EvaluateAsync<string?>("localStorage.getItem('quantityInBase')");
                var state = await toggle.IsCheckedAsync();
                throw new InvalidOperationException(
                    $"数量の表示の切り替えが保存されなかった。期待={(on ? "1" : "0")}、保存された値={saved ?? "(なし)"}、スイッチ={state}、"
                    + $"ブラウザのメッセージ=[{string.Join(" / ", messages)}]");
            }
        }
        finally
        {
            page.PageError -= OnError;
            page.Console -= OnConsole;
        }
    }
}
