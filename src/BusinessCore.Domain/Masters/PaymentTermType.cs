using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Masters;

/// <summary>入金予定日の決め方。</summary>
public enum PaymentTermType
{
    /// <summary>締日の○か月後の指定日を入金予定日にする。</summary>
    [Display(Name = "○か月後の指定日")]
    MonthAndDay = 1,

    /// <summary>締日から○日後を入金予定日にする。</summary>
    [Display(Name = "締日から○日後")]
    DaysAfterClosing = 2,
}
