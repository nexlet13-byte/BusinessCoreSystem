using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Masters;

/// <summary>入金予定日の決め方。</summary>
public enum PaymentTermType
{
    [Display(Name = "○か月後の指定日")]
    MonthAndDay = 1,

    [Display(Name = "締日から○日後")]
    DaysAfterClosing = 2,
}
