using Microsoft.AspNetCore.Mvc;

namespace IdentityService.Controllers;

[ApiController]
[Route("api/[controller]")]
public class UsersController : ControllerBase
{
    private static readonly string[] UserNames = { "Alice", "Bob" };

    [HttpGet]
    public IActionResult GetUsers()
    {
        return Ok(UserNames);
    }

    [HttpGet("{id}")]
    public IActionResult GetUser(int id)
    {
        return Ok(new { Id = id, Name = "Alice" });
    }
}
