namespace Promise.Comp;

public class AppState
{
    public bool IsSignedIn { get; set; }

    public bool IsSignedInChecking { get; set; }

    public bool IsSignedInChecked { get; set; }

    public bool IsCutOff { get; set; }
    
    public bool IsUpdateRequired { get; set; }

    // Where to go after sign in; deliberately kept by Clean()
    public string? ReturnRoute { get; set; }

    public long UserId { get; set; }

    public string? Username { get; set; }

    public string? Token { get; set; }

    public byte? UserCurrencyId { get; set; }

    public string? UserCurrencyCode { get; set; }

    public double? UserCurrencyRate { get; set; }

    public bool IsDarkTheme { get; private set; }
    public bool SavedDarkTheme { get; set; }
    public string? ThemeError { get; set; }
    public event EventHandler? ThemeChanged;

    public void SetTheme(bool dark)
    {
        IsDarkTheme = dark;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Clean()
    {
        IsSignedIn = false;
        IsSignedInChecking = false;
        IsSignedInChecked = false;
        UserId = 0;
        Username = null;
        Token = null;
        UserCurrencyId = null;
        UserCurrencyCode = null;
        UserCurrencyRate = null;
        SavedDarkTheme = false;
        ThemeError = null;
        SetTheme(false);
    }
}
