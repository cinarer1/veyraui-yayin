using System.Text;

namespace VeyraUI.Presentation.Rules;

public interface IReportSender { Task<bool> SendAsync(string url, string json); }

/// <summary>Posts the report to the Apps Script endpoint; success only if it answers {"ok":true}.</summary>
public sealed class HttpReportSender : IReportSender
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 10_000 };

    public async Task<bool> SendAsync(string url, string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await Client.PostAsync(url, content);
        if (!response.IsSuccessStatusCode) return false;
        return (await response.Content.ReadAsStringAsync()).Replace(" ", "").Contains("\"ok\":true");
    }
}
