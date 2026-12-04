namespace UavPms.IdentityService.Application.Common.Utilities;

/// <summary>Độ mạnh tối thiểu cho mật khẩu mới khi user tự đổi hoặc đặt lại mật khẩu.</summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;
    public const string WeakPasswordCode = "WEAK_PASSWORD";
    public const string WeakPasswordMessage =
        "Mật khẩu mới phải có ít nhất 8 ký tự, gồm chữ hoa, chữ thường, chữ số và ký tự đặc biệt.";

    public static bool IsStrong(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            return false;

        var hasUpper = password.Any(char.IsUpper);
        var hasLower = password.Any(char.IsLower);
        var hasDigit = password.Any(char.IsDigit);
        // Ký tự đặc biệt: mọi ký tự không phải chữ, số hay khoảng trắng.
        var hasSpecial = password.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c));
        return hasUpper && hasLower && hasDigit && hasSpecial;
    }
}
