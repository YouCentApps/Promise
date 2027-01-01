namespace Promise.Common.Models;

public sealed class ThemePreferenceRequest
{
    public string? Login { get; set; }
    public bool? IsDarkTheme { get; set; }
}

public sealed class ThemePreferenceResponse : ApiResponse
{
    public bool IsDarkTheme { get; set; }
}
