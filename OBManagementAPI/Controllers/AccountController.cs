using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OBManagementAPI.Models;
using System.Text.RegularExpressions;

namespace OBManagementAPI.Controllers
{
    [ApiController]
    [Route("api/account")]
    public class AccountController : ControllerBase
    {
        private readonly ObmanagementContext _context;
        private readonly IWebHostEnvironment _env;

        public AccountController(ObmanagementContext context, IWebHostEnvironment env)
        {
            _context = context;
            _env = env;
        }

        // GET /api/account/profile/{id}
        [HttpGet("profile/{id}")]
        public async Task<IActionResult> GetProfile(int id)
        {
            var acc = await _context.Accounts.FirstOrDefaultAsync(a => a.Id == id);
            if (acc == null) return NotFound(new { message = "Account not found" });

            string roleText = acc.Role == 1 ? "Office Boy" : acc.Role == 2 ? "Faculty" : "Supervisor";

            // Role-specific data (sirf existing tables se)
            var floors = new List<string>();
            var offices = new List<string>();
            object stats = new { };

            if (acc.Role == 1) // Office Boy: assigned floors
            {
                floors = await _context.OfficeBoyAssignedFloors
                    .Where(f => f.OfficeBoyAccountId == id && f.Status == "Active")
                    .Select(f => f.Floor.Number ?? "")
                    .Distinct().ToListAsync();

                int pending = await _context.Tasks.CountAsync(t => t.OfficeBoyAccountId == id && t.Status == "Pending");
                int done = await _context.Tasks.CountAsync(t => t.OfficeBoyAccountId == id && t.Status == "Completed");
                stats = new { pendingTasks = pending, completedTasks = done };
            }
            else if (acc.Role == 2) // Faculty: assigned offices + floors
            {
                var rows = await _context.FacultyMemberOffices
                    .Where(f => f.FacultyAccountId == id)
                    .Select(f => new { office = f.Office.OfficeName, floor = f.Office.BuildingFloor.Number })
                    .ToListAsync();
                offices = rows.Select(r => r.office ?? "").Distinct().ToList();
                floors = rows.Select(r => r.floor ?? "").Distinct().ToList();

                int assigned = await _context.Tasks.CountAsync(t => t.FacultyAccountId == id);
                stats = new { tasksAssigned = assigned };
            }
            else // Supervisor: overall counts
            {
                stats = new
                {
                    totalOfficeBoys = await _context.Accounts.CountAsync(a => a.Role == 1),
                    totalFaculty = await _context.Accounts.CountAsync(a => a.Role == 2),
                    totalFloors = await _context.BuildingFloors.CountAsync()
                };
            }

            return Ok(new
            {
                id = acc.Id,
                name = acc.Name,
                role = acc.Role,
                roleText,
                imagePath = acc.ImagePath,
                floors,
                offices,
                stats
            });
        }

        // POST /api/account/upload-profile-image/{id}   (multipart, field name: "image")
        [HttpPost("upload-profile-image/{id}")]
        public async Task<IActionResult> UploadProfileImage(int id, IFormFile image)
        {
            var acc = await _context.Accounts.FindAsync(id);
            if (acc == null) return NotFound(new { message = "Account not found" });

            if (image == null || image.Length == 0)
                return BadRequest(new { message = "No image provided" });

            if (image.Length > 5 * 1024 * 1024)
                return BadRequest(new { message = "Image must be under 5 MB" });

            var ext = Path.GetExtension(image.FileName).ToLowerInvariant();
            var allowed = new[] { ".jpg", ".jpeg", ".png", ".webp" };
            if (!allowed.Contains(ext))
                return BadRequest(new { message = "Only jpg, png or webp allowed" });

            var root = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");
            var folder = Path.Combine(root, "profile_images");
            Directory.CreateDirectory(folder);

            // Purani image delete karo
            if (!string.IsNullOrEmpty(acc.ImagePath))
            {
                var old = Path.Combine(root, acc.ImagePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                if (System.IO.File.Exists(old)) System.IO.File.Delete(old);
            }


            // Account Name se image ka filename generate karo
            var fileName = acc.Name.Trim().ToLowerInvariant();

            // Spaces ko hyphen mein convert karo
            fileName = Regex.Replace(fileName, @"\s+", "-");

            // Special characters remove karo
            fileName = Regex.Replace(fileName, @"[^a-z0-9-]", "");

            // Extension add karo
            fileName = fileName + ext;

            // Image save karo
            var filePath = Path.Combine(folder, fileName);

            using (var stream = new FileStream(filePath, FileMode.Create))
            {
                await image.CopyToAsync(stream);
            }

            // Database mein image path save karo
            acc.ImagePath = $"/profile_images/{fileName}";

            await _context.SaveChangesAsync();

           // await _context.SaveChangesAsync();

            return Ok(new { message = "Profile image updated", imagePath = acc.ImagePath });
        }
    }
}