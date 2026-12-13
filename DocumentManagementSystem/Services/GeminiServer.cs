using System.Text;
using System.Text.Json;
namespace DocumentManagementSystem.Services {
    public class GeminiService
    {
        private readonly HttpClient _http = new();
        private readonly string _apiKey =
            Environment.GetEnvironmentVariable("GEMINI_API_KEY"
            )
            ?? throw new Exception("API key missing");
        public async Task<string> SendPromptAsync
        (string text
        )
        {
            var payload = new
            {
                contents = new[]
                {
                    new
                    {
                        parts = new[] { new { text } }
                    }
                }
            };
            var body = new StringContent(
                JsonSerializer.Serialize(payload),
                Encoding.UTF8,
                "application/json"
            );
            _http.DefaultRequestHeaders.Add("X-goog-api-key", _apiKey);
            var response = await _http.PostAsync(
                "https://generativelanguage.googleapis.com/v1beta/models/{MODEL_NAME}:generateContent",
                body
            );
            if (!response.IsSuccessStatusCode)
            {
                return "API request failed";
            }
            return await response.Content.ReadAsStringAsync();
        }
    }
}