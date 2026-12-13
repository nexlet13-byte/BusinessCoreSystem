namespace BusinessCore.Web.Models;

/// <summary>エラー画面の表示内容。</summary>
public class ErrorViewModel
{
    /// <summary>リクエストの識別子。</summary>
    public string? RequestId { get; set; }

    /// <summary>識別子を表示するか。</summary>
    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);
}
