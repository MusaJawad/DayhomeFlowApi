using System.Security.Claims;
using DayhomeFlowApi.Data;
using DayhomeFlowApi.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DayhomeFlowApi.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class InvoicesController : ControllerBase
{
    private readonly DayhomeFlowContext _context;

    public InvoicesController(DayhomeFlowContext context)
    {
        _context = context;
    }

    private int GetCurrentUserId()
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userIdClaim))
        {
            throw new UnauthorizedAccessException("User ID claim is missing.");
        }

        return int.Parse(userIdClaim);
    }

    private static decimal RoundToNearestQuarter(decimal hours)
    {
        return Math.Round(hours * 4, MidpointRounding.AwayFromZero) / 4;
    }

    private static decimal CalculateHours(TimeSpan? dropOffTime, TimeSpan? pickUpTime)
    {
        if (dropOffTime == null || pickUpTime == null)
        {
            return 0;
        }

        var duration = pickUpTime.Value - dropOffTime.Value;

        if (duration.TotalMinutes <= 0)
        {
            return 0;
        }

        return RoundToNearestQuarter((decimal)duration.TotalHours);
    }

    [HttpGet("preview")]
    public async Task<ActionResult<InvoicePreviewDto>> Preview(
        [FromQuery] int year,
        [FromQuery] int month)
    {
        var userId = GetCurrentUserId();

        if (month < 1 || month > 12)
        {
            return BadRequest(new { message = "Month must be between 1 and 12." });
        }

        var daysInMonth = DateTime.DaysInMonth(year, month);

        var startDate = new DateTime(year, month, 1);
        var endDate = startDate.AddMonths(1);

        var children = await _context.Children
            .Where(c => c.UserId == userId && c.IsActive)
            .OrderBy(c => c.FirstName)
            .ThenBy(c => c.LastName)
            .ToListAsync();

        var attendanceRecords = await _context.AttendanceRecords
            .Where(a =>
                a.UserId == userId &&
                a.Date >= startDate &&
                a.Date < endDate)
            .ToListAsync();

        var invoiceLines = new List<InvoiceChildLineDto>();

        foreach (var child in children)
        {
            var childRecords = attendanceRecords
                .Where(a => a.ChildId == child.Id)
                .ToList();

            var dayDtos = new List<InvoiceDayDto>();
            decimal totalHours = 0;

            for (int day = 1; day <= daysInMonth; day++)
            {
                var record = childRecords.FirstOrDefault(a => a.Date.Day == day);

                string value = "X";

                if (record != null)
                {
                    if (!record.WasPresent)
                    {
                        value = "A";
                    }
                    else
                    {
                        var hours = CalculateHours(record.DropOffTime, record.PickUpTime);

                        if (hours > 0)
                        {
                            value = hours.ToString("0.##");
                            totalHours += hours;
                        }
                        else
                        {
                            value = "P";
                        }
                    }
                }

                dayDtos.Add(new InvoiceDayDto
                {
                    Day = day,
                    Value = value
                });
            }

            var presentDays = childRecords.Count(a => a.WasPresent);
            var contractFee = presentDays * child.DailyRate;

            invoiceLines.Add(new InvoiceChildLineDto
            {
                ChildId = child.Id,
                ChildName = $"{child.FirstName} {child.LastName}",
                Days = dayDtos,
                TotalHours = totalHours,
                ContractFee = contractFee
            });
        }

        var subTotal = invoiceLines.Sum(line => line.ContractFee);

        var preview = new InvoicePreviewDto
        {
            Month = month,
            Year = year,
            DaysInMonth = daysInMonth,
            Children = invoiceLines,
            SubTotal = subTotal,
            AgencyFees = 0,
            LiabilityInsurance = 0,
            StoryparkDeduction = 0,
            TrainingCourses = 0,
            Deductions = 0,
            Additions = 0,
            TotalPaid = subTotal
        };

        return Ok(preview);
    }
}