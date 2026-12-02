using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OBManagementAPI.Models;

namespace OBManagementAPI.Controllers
{
    [ApiController]
    [Route("api/leave")]
    public class LeaveController : ControllerBase
    {
        private readonly ObmanagementContext _context;

        public LeaveController(ObmanagementContext context)
        {
            _context = context;
        }

        // ─────────────────────────────────────────────────────
        // 1. Leave quota summary — OfficeBoy ki saal ki leave
        // GET /api/leave/quota-summary/{officeBoyId}
        // ─────────────────────────────────────────────────────
        [HttpGet("quota-summary/{officeBoyId}")]
        public async Task<IActionResult> GetQuotaSummary(int officeBoyId)
        {
            var officeBoy = await _context.Accounts
                .FirstOrDefaultAsync(a => a.Id == officeBoyId && a.Role == 1);

            if (officeBoy == null)
                return NotFound(new { message = "Office boy not found" });

            const int totalQuota = 20;
            var currentYear = DateTime.Now.Year;
            var currentMonth = DateTime.Now.Month;

            // Is saal ki approved leaves
            var approvedThisYear = await _context.OfficeBoyLeaves
                .Where(l =>
                    l.OfficeBoyAccountId == officeBoyId &&
                    l.Status == "Approved" &&
                    l.ApprovedStartDate.HasValue &&
                    l.ApprovedStartDate.Value.Year == currentYear)
                .ToListAsync();

            var totalUsedThisYear = approvedThisYear.Sum(l => l.ApprovedDays ?? 0);

            var usedThisMonth = approvedThisYear
                .Where(l => l.ApprovedStartDate!.Value.Month == currentMonth)
                .Sum(l => l.ApprovedDays ?? 0);

            var remainingDays = totalQuota - totalUsedThisYear;

            return Ok(new
            {
                officeBoyId = officeBoy.Id,
                officeBoyName = officeBoy.Name,
                totalQuota = totalQuota,
                remainingDays = remainingDays,
                usedThisMonth = usedThisMonth,
                monthlyLimit = 3,
                totalUsedThisYear = totalUsedThisYear
            });
        }

        //// ─────────────────────────────────────────────────────
        //// 2. Replacement candidates — workload ke hisaab se sorted
        //// GET /api/leave/replacement-candidates?targetFloorId=1&startDate=...&endDate=...
        //// ─────────────────────────────────────────────────────
        //[HttpGet("replacement-candidates")]
        //public async Task<IActionResult> GetReplacementCandidates(
        //    [FromQuery] int targetFloorId,
        //    [FromQuery] DateTime startDate,
        //    [FromQuery] DateTime endDate)
        //{
        //    // Step 1 — Us floor ke active office boys nikalo
        //    var activeOfficeBoyIds = await _context.OfficeBoyAssignedFloors
        //        .Where(f => f.FloorId == targetFloorId && f.Status == "Active")
        //        .Select(f => f.OfficeBoyAccountId)
        //        .Distinct()
        //        .ToListAsync();

        //    // Step 2 — Jo already leave par hain (target dates overlap) unko exclude karo
        //    var onLeaveIds = await _context.OfficeBoyLeaves
        //        .Where(l =>
        //            l.Status == "Approved" &&
        //            l.ApprovedStartDate.HasValue &&
        //            l.ApprovedEndDate.HasValue &&
        //            l.ApprovedStartDate.Value <= endDate &&
        //            l.ApprovedEndDate.Value >= startDate)
        //        .Select(l => l.OfficeBoyAccountId)
        //        .ToListAsync();

        //    var eligibleIds = activeOfficeBoyIds
        //        .Where(id => !onLeaveIds.Contains(id))
        //        .ToList();

        //    if (!eligibleIds.Any())
        //        return Ok(new List<object>());

        //    // Step 3 — Har candidate ke pending tasks count karo + floor name lao
        //    var candidates = new List<dynamic>();

        //    foreach (var id in eligibleIds)
        //    {
        //        var account = await _context.Accounts.FindAsync(id);
        //        if (account == null) continue;

        //        var pendingTaskCount = await _context.Tasks
        //            .CountAsync(t => t.OfficeBoyAccountId == id && t.Status == "Pending");

        //        var floorInfo = await _context.OfficeBoyAssignedFloors
        //            .Include(f => f.Floor)
        //            .Where(f => f.OfficeBoyAccountId == id && f.Status == "Active")
        //            .Select(f => f.Floor.Number)
        //            .FirstOrDefaultAsync();

        //        candidates.Add(new
        //        {
        //            id = account.Id,
        //            name = account.Name,
        //            floor = floorInfo,
        //            pendingTaskCount = pendingTaskCount
        //        });
        //    }

        //    // Step 4 — Lowest workload pehle (ascending sort)
        //    var sorted = candidates
        //        .OrderBy(c => (int)c.pendingTaskCount)
        //        .ToList();

        //    // Step 5 — Workload label banao aur top wale ko recommended mark karo
        //    var result = sorted.Select((c, index) => new
        //    {
        //        id = c.id,
        //        name = c.name,
        //        floor = c.floor,
        //        pendingTaskCount = c.pendingTaskCount,
        //        workloadLabel = GetWorkloadLabel((int)c.pendingTaskCount),
        //        isRecommended = index == 0
        //    }).ToList();

        //    return Ok(result);
        //}
        //-------------------------------------------------------------------------------------------------
        // ─────────────────────────────────────────────────────
        // 2. Replacement candidates — saare floors ke saare active office boys
        // GET /api/leave/replacement-candidates?startDate=...&endDate=...
        //
        // LOGIC:
        //   Account table se saare Role=1 office boys lete hain (master list)
        //   → OfficeBoyAssignedFloors se inactive wale hata dete hain
        //   → Bache hue = Active assigned + Naye boys (jinka koi assignment nahi)
        //   → Leave pe walon ko hata dete hain
        //   → Sabse kam pending tasks wale ko recommend karte hain
        // ─────────────────────────────────────────────────────
        [HttpGet("replacement-candidates")]
        public async Task<IActionResult> GetReplacementCandidates(
            [FromQuery] DateTime startDate,
            [FromQuery] DateTime endDate)
        {
            // ─────────────────────────────────────────────
            // Step 1: Account table se SAARE office boys nikalo (Role = 1)
            // Yeh master list hai — isme active bhi hain, inactive bhi, aur
            // naye boys bhi (jinka abhi tak koi floor assign nahi hua).
            // ─────────────────────────────────────────────
            var allOfficeBoyIds = await _context.Accounts
                .Where(a => a.Role == 1)
                .Select(a => a.Id)
                .ToListAsync();

            if (!allOfficeBoyIds.Any())
                return Ok(new List<object>());

            // ─────────────────────────────────────────────
            // Step 2: OfficeBoyAssignedFloors se INACTIVE walon ki list nikalo
            // Matlab: jinka Status "Active" NAHI hai (Inactive / Removed / etc.)
            // ─────────────────────────────────────────────
            var inactiveIds = await _context.OfficeBoyAssignedFloors
                .Where(f => f.Status != "Active")
                .Select(f => f.OfficeBoyAccountId)
                .Distinct()
                .ToListAsync();

            // ─────────────────────────────────────────────
            // Step 3: Inactive walon ko hata do (Except use karke)
            // Result: bache hue = Active assigned boys + Naye boys
            // NOTE: Naye boys isliye bach jate hain kyunki woh inactiveIds me
            //       nahi hote (unka koi row hi nahi hota AssignedFloors me)
            // ─────────────────────────────────────────────
            var activeOfficeBoyIds = allOfficeBoyIds
                .Except(inactiveIds)
                .ToList();

            if (!activeOfficeBoyIds.Any())
                return Ok(new List<object>());

            // ─────────────────────────────────────────────
            // Step 4: Jo already approved leave par hain (target dates overlap)
            // unko exclude karo
            // ─────────────────────────────────────────────
            var onLeaveIds = await _context.OfficeBoyLeaves
                .Where(l =>
                    l.Status == "Approved" &&
                    l.ApprovedStartDate.HasValue &&
                    l.ApprovedEndDate.HasValue &&
                    l.ApprovedStartDate.Value <= endDate &&
                    l.ApprovedEndDate.Value >= startDate)
                .Select(l => l.OfficeBoyAccountId)
                .ToListAsync();

            var eligibleIds = activeOfficeBoyIds
                .Where(id => !onLeaveIds.Contains(id))
                .ToList();

            if (!eligibleIds.Any())
                return Ok(new List<object>());

            // ─────────────────────────────────────────────
            // Step 5: Sab candidates ka data ek saath lao (N+1 queries avoid)
            // ─────────────────────────────────────────────

            // 5a. Candidates ke naam
            var accounts = await _context.Accounts
                .Where(a => eligibleIds.Contains(a.Id))
                .Select(a => new { a.Id, a.Name })
                .ToListAsync();

            // 5b. Har candidate ke Pending tasks ka count
            var pendingCounts = await _context.Tasks
                .Where(t => eligibleIds.Contains(t.OfficeBoyAccountId)
                            && t.Status == "Pending")
                .GroupBy(t => t.OfficeBoyAccountId)
                .Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count);

            // 5c. Floor number (agar Active assignment hai)
            // Agar candidate naya hai (koi assignment nahi), toh floorMap me
            // uski entry nahi hogi — usko 'isNew = true' mark karenge
            var floorMap = await _context.OfficeBoyAssignedFloors
                .Include(f => f.Floor)
                .Where(f => eligibleIds.Contains(f.OfficeBoyAccountId)
                            && f.Status == "Active")
                .GroupBy(f => f.OfficeBoyAccountId)
                .Select(g => new
                {
                    Id = g.Key,
                    FloorNumber = g.Select(f => f.Floor.Number).FirstOrDefault()
                })
                .ToDictionaryAsync(x => x.Id, x => x.FloorNumber);

            // ─────────────────────────────────────────────
            // Step 6: Candidate list banao + sabse kam kaam wale ko upar rakho
            // isNew = true agar candidate ka koi floor assign nahi (naya boy)
            // ─────────────────────────────────────────────
            var candidates = accounts
                .Select(a => new
                {
                    id = a.Id,
                    name = a.Name,
                    floor = floorMap.ContainsKey(a.Id) ? floorMap[a.Id] : (string?)null,
                    pendingTaskCount = pendingCounts.ContainsKey(a.Id) ? pendingCounts[a.Id] : 0,
                    isNew = !floorMap.ContainsKey(a.Id)   //  naya boy flag
                })
                .OrderBy(c => c.pendingTaskCount)   // sabse kam kaam pehle
                .ThenBy(c => c.name)                // tie ho toh naam se
                .ToList();

            // ─────────────────────────────────────────────
            // Step 7: Workload label lagao aur top wale ko recommended mark karo
            // ─────────────────────────────────────────────
            var result = candidates.Select((c, index) => new
            {
                id = c.id,
                name = c.name,
                floor = c.floor,
                pendingTaskCount = c.pendingTaskCount,
                isNew = c.isNew,
                workloadLabel = GetWorkloadLabel(c.pendingTaskCount),
                isRecommended = index == 0   // sabse kam workload wala
            }).ToList();

            return Ok(result);
        }

        //-------------------------------------------------------------------------------------------------
        private string GetWorkloadLabel(int count)
        {
            if (count <= 1) return "Low Workload";
            if (count <= 3) return "Moderate Workload";
            return "High Workload";
        }

        // ─────────────────────────────────────────────────────
        // 3. Approve & Swap
        // POST /api/leave/approve-and-swap
        // ─────────────────────────────────────────────────────
        [HttpPost("approve-and-swap")]
        public async Task<IActionResult> ApproveAndSwap([FromBody] ApproveSwapRequest req)
        {
            var leave = await _context.OfficeBoyLeaves.FindAsync(req.LeaveRequestId);
            if (leave == null)
                return NotFound(new { message = "Leave request not found" });

            if (leave.Status != "Pending")
                return BadRequest(new { message = "This leave request has already been processed" });

            // Replacement office boy role check karo
            var replacement = await _context.Accounts
                .FirstOrDefaultAsync(a => a.Id == req.ReplacementOfficeBoyId && a.Role == 1);

            if (replacement == null)
                return BadRequest(new { message = "Replacement must be a valid Office Boy" });

            // Agar approved days requested days se different hain to remarks zaroori hain
            if (req.ApprovedDays != leave.RequestedDays &&
                string.IsNullOrWhiteSpace(req.SupervisorRemarks))
            {
                return BadRequest(new
                {
                    message = "Supervisor remarks are required when approved days differ from requested days"
                });
            }

            // Start date — custom diya hai to wahi use karo, warna original
            var approvedStart = req.CustomApprovedStartDate ?? leave.RequestedStartDate;
            var approvedEnd = approvedStart.AddDays(req.ApprovedDays - 1);

            leave.ApprovedStartDate = approvedStart;
            leave.ApprovedEndDate = approvedEnd;
            leave.ApprovedDays = req.ApprovedDays;
            leave.SupervisorRemarks = req.SupervisorRemarks;
            leave.ReplacementOfficeBoyId = req.ReplacementOfficeBoyId;
            leave.Status = "Approved";

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Leave approved and duty swapped successfully",
                leaveId = leave.Id,
                approvedStartDate = leave.ApprovedStartDate,
                approvedEndDate = leave.ApprovedEndDate
            });
        }

        // ─────────────────────────────────────────────────────
        // 4. Reject
        // POST /api/leave/reject
        // ─────────────────────────────────────────────────────
        [HttpPost("reject")]
        public async Task<IActionResult> Reject([FromBody] RejectLeaveRequest req)
        {
            var leave = await _context.OfficeBoyLeaves.FindAsync(req.LeaveRequestId);
            if (leave == null)
                return NotFound(new { message = "Leave request not found" });

            if (leave.Status != "Pending")
                return BadRequest(new { message = "This leave request has already been processed" });

            leave.Status = "Rejected";
            leave.SupervisorRemarks = req.SupervisorRemarks;

            await _context.SaveChangesAsync();

            return Ok(new { message = "Leave request rejected" });
        }

        // ─────────────────────────────────────────────────────
        // 5. (Helper) Sab pending leave requests — Supervisor list ke liye
        // GET /api/leave/pending
        // ─────────────────────────────────────────────────────
        [HttpGet("pending")]
        public async Task<IActionResult> GetPendingLeaves()
        {
            var leaves = await _context.OfficeBoyLeaves
                .Include(l => l.OfficeBoyAccount)
                .Where(l => l.Status == "Pending")
                .OrderByDescending(l => l.CreatedAt)
                .Select(l => new
                {
                    id = l.Id,
                    officeBoyId = l.OfficeBoyAccountId,
                    officeBoyName = l.OfficeBoyAccount.Name,
                    requestedStartDate = l.RequestedStartDate,
                    requestedEndDate = l.RequestedEndDate,
                    requestedDays = l.RequestedDays,
                    reason = l.Reason,
                    createdAt = l.CreatedAt,
                    // 👇 YEH ADD KARO
                    targetFloorId = l.OfficeBoyAccount.OfficeBoyAssignedFloors
                        .Where(f => f.Status == "Active")
                        .Select(f => f.FloorId)
                        .FirstOrDefault()
                })
                .ToListAsync();

            return Ok(leaves);
        }
        // ─────────────────────────────────────────────────────
        // 6. (Helper) OfficeBoy khud leave request submit kare
        // POST /api/leave/request
        // ─────────────────────────────────────────────────────
        [HttpPost("request")]
        public async Task<IActionResult> RequestLeave([FromBody] CreateLeaveRequest req)
        {
            var officeBoy = await _context.Accounts
                .FirstOrDefaultAsync(a => a.Id == req.OfficeBoyAccountId && a.Role == 1);

            if (officeBoy == null)
                return BadRequest(new { message = "Office boy not found" });

            if (req.EndDate < req.StartDate)
                return BadRequest(new { message = "End date cannot be before start date" });

            var days = (req.EndDate - req.StartDate).Days + 1;

            var leave = new OfficeBoyLeave
            {
                OfficeBoyAccountId = req.OfficeBoyAccountId,
                RequestedStartDate = req.StartDate,
                RequestedEndDate = req.EndDate,
                RequestedDays = days,
                Reason = req.Reason,
                Status = "Pending",
                CreatedAt = DateTime.Now
            };

            _context.OfficeBoyLeaves.Add(leave);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Leave request submitted", leaveId = leave.Id });
        }
    }

    // ─── Request DTOs ───────────────────────────────────────
    public class ApproveSwapRequest
    {
        public int LeaveRequestId { get; set; }
        public int ApprovedDays { get; set; }
        public DateTime? CustomApprovedStartDate { get; set; }
        public int ReplacementOfficeBoyId { get; set; }
        public string? SupervisorRemarks { get; set; }
    }

    public class RejectLeaveRequest
    {
        public int LeaveRequestId { get; set; }
        public string? SupervisorRemarks { get; set; }
    }

    public class CreateLeaveRequest
    {
        public int OfficeBoyAccountId { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string? Reason { get; set; }
    }
}