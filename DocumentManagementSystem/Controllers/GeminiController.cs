using DocumentManagementSystem.Services;
using Microsoft.AspNetCore.Mvc;
namespace DocumentManagementSystem.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class GeminiController(GeminiService service) : ControllerBase
    {
        [HttpPost("summarize")]
        public async Task<IActionResult> Summarize([FromBody] PromptRequest req)
        {
            var result = await service.SendPromptAsync(req.Text);
            return Ok(result);
        }
    }
    public record PromptRequest(string Text);
}