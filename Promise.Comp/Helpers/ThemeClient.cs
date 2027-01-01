using System.Net.Http.Headers;
using System.Net.Http.Json;
using Promise.Common.Models;

namespace Promise.Comp;

public static class ThemeClient
{
    public static async Task<ThemePreferenceResponse> SendAsync(string api, AppState state, bool? preference = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        try
        {
            using var client = new HttpClient();
            using var request = new HttpRequestMessage(preference.HasValue ? HttpMethod.Put : HttpMethod.Post, $"{api}/themepreference");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", state.Token);
            request.Content = JsonContent.Create(new ThemePreferenceRequest { Login = state.Username, IsDarkTheme = preference });
            using var response = await client.SendAsync(request).ConfigureAwait(false);
            var result = await response.Content.ReadFromJsonAsync<ThemePreferenceResponse>().ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || result is null || !result.Success)
                return new ThemePreferenceResponse { Error = result?.Error ?? "Could not load or save your theme preference." };
            return result;
        }
        catch (HttpRequestException ex)
        {
            MainLogger.LogError("Theme preference network error: " + ex.Message);
            return new ThemePreferenceResponse { Error = "Could not connect to load or save your theme preference." };
        }
        catch (TaskCanceledException ex)
        {
            MainLogger.LogError("Theme preference request timed out: " + ex.Message);
            return new ThemePreferenceResponse { Error = "The theme preference request timed out." };
        }
        catch (System.Text.Json.JsonException ex)
        {
            MainLogger.LogError("Invalid theme preference response: " + ex.Message);
            return new ThemePreferenceResponse { Error = "Invalid theme preference response." };
        }
    }
}
