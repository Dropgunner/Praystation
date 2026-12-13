using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace Content.Server.Praystation;

internal enum HandoffResult { Failed, Expired, Hold, Offer }

/// <summary>Only called after a nearby request with the Assistant holding the missing tube.</summary>
internal static class LocalHandoff
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
    }) { Timeout = Timeout, MaxResponseContentBufferSize = 16384 };

    internal static async Task<HandoffResult> Decide(bool breakerOn)
    {
        var request = new
        {
            model = "qwen2.5:3b-instruct",
            system = "You are the Assistant in a cooperative station simulation. Your shared goal is to restore the light. It needs both power and an installed tube. The Engineer can operate the breaker and install tubes. You control only the tube in your hand. Decide between hold (keep possession) and offer (put it on the floor within reach of both crew).",
            prompt = JsonSerializer.Serialize(new
            {
                breakerOn, lightLit = false, fixtureEmpty = true, holdingTube = true, nearbyEngineerRequestedTube = true,
            }),
            format = new { type = "string", @enum = new[] { "hold", "offer" } },
            stream = false,
            options = new { temperature = 0, num_predict = 12, num_ctx = 2048 },
        };
        try
        {
            using var response = await Client.PostAsJsonAsync("http://127.0.0.1:11434/api/generate", request)
                .ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? ParseReply(await response.Content.ReadAsStringAsync().ConfigureAwait(false))
                : HandoffResult.Failed;
        }
        catch (OperationCanceledException)
        {
            return HandoffResult.Expired;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            return HandoffResult.Failed;
        }
    }

    internal static HandoffResult ParseReply(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("error", out _) ||
            !root.TryGetProperty("done", out var done) || done.ValueKind != JsonValueKind.True ||
            !root.TryGetProperty("done_reason", out var reason) || reason.ValueKind != JsonValueKind.String || !reason.ValueEquals("stop") ||
            !root.TryGetProperty("response", out var reply) || reply.ValueKind != JsonValueKind.String)
            return HandoffResult.Failed;

        return reply.GetString() switch
        {
            "\"offer\"" => HandoffResult.Offer,
            "\"hold\"" => HandoffResult.Hold,
            _ => HandoffResult.Failed,
        };
    }
}
