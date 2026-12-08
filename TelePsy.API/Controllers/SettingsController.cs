using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TelePsy.BLL.Interfaces;

namespace TelePsy.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class SettingsController : ControllerBase
    {
        private readonly IAdminService _adminService;

        public SettingsController(IAdminService adminService)
        {
            _adminService = adminService;
        }

        [HttpGet("social-links")]
        [AllowAnonymous]
        public async Task<IActionResult> GetSocialLinks(CancellationToken cancellationToken = default)
        {
            var links = await _adminService.GetSocialLinksAsync(cancellationToken);
            return Ok(links);
        }
    }
}
