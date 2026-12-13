namespace UavPms.Shared.Contracts.Constants;

/// <summary>
/// Lan can phan trang dung chung (C-05: page/pageSize 1-based).
/// Khong dat trong SystemSettings: day la gioi han ky thuat chong keo het bang,
/// khong phai nguong nghiep vu, va khong ai can chinh luc chay.
/// </summary>
public static class PagingDefaults
{
    /// <summary>Tran pageSize cho moi API danh sach; vuot thi tra 400.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Thong bao 400 dung chung khi pageSize vuot tran.</summary>
    public const string MaxPageSizeMessage = "PageSize must be less than or equal to 100.";
}
