namespace BusinessCore.Web.Models;

/// <summary>印影の登録欄。</summary>
public sealed record SealPanelViewModel(string Title, int? ImageId, string UploadAction, string DeleteAction);
