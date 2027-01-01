using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Promise.Common.Models;

namespace Promise.Comp;

internal static class MarketplaceClient
{
    private static readonly HttpClient httpClient = new();

    // Posts to /marketplace/{path}; an expired session sends the user to sign out
    public static async Task<T> PostAsync<T>(string api, AppState appState, NavigationManager navigation,
        string path, MarketplaceRequest body, string? password = null) where T : ApiResponse, new()
    {
        body.User = new User { Login = appState.Username, Id = appState.UserId, Password = password };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"{api}/marketplace/{path}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", appState.Token);
            request.Content = JsonContent.Create(body, body.GetType());

            using var response = await httpClient.SendAsync(request).ConfigureAwait(true);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                navigation.NavigateTo("/signout");
                return new T { Error = "Your session is expired, please sign in again." };
            }
            var result = await response.Content.ReadFromJsonAsync<T>().ConfigureAwait(true);
            if (result is not null && (response.IsSuccessStatusCode || !result.Success))
            {
                return result;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
        {
            MainLogger.LogError($"Marketplace request '{path}' failed: {ex.Message}");
        }
        return new T { Error = "Sorry, something went wrong. Please check your connection and try again." };
    }
}
