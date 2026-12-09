using Microsoft.EntityFrameworkCore;
using OSAutoRepair.Data;
using OSAutoRepair.Models;

namespace OSAutoRepair.Services
{
    /// <summary>
    /// Encapsulates shop scheduling rules, 5-bay capacity checks, and automatic bay assignment.
    /// </summary>
    public class SchedulingService
    {
        private readonly ApplicationDbContext _context;

        /// <summary>
        /// Initializes a new instance of the <see cref="SchedulingService"/> class.
        /// </summary>
        /// <param name="context">The database context used to query appointments and closed dates.</param>
        public SchedulingService(ApplicationDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// Checks whether the shop is closed on the specified date.
        /// </summary>
        /// <param name="date">The calendar date to check.</param>
        /// <returns><c>true</c> if the date is listed in ClosedDates; otherwise, <c>false</c>.</returns>
        public async Task<bool> IsDateClosedAsync(DateTime date)
        {
            var targetDate = date.Date;

            if (targetDate.DayOfWeek == DayOfWeek.Sunday || targetDate.DayOfWeek == DayOfWeek.Monday)
            {
                return true;
            }

            return await _context.ClosedDates
                .AnyAsync(c => c.Date.Date == targetDate);
        }

        /// <summary>
        /// Retrieves available starting hours (9:00 AM to 4:00 PM) for a public booking on the specified date.
        /// </summary>
        /// <param name="date">The requested appointment date.</param>
        /// <param name="durationHours">The expected duration of the service in hours (defaults to 1).</param>
        /// <returns>A list of open starting hours (9 through 16) that can accommodate the requested duration.</returns>
        public async Task<List<int>> GetAvailableHoursAsync(DateTime date, int durationHours = 1)
        {
            var targetDate = date.Date;

            // Enforce the 2-day public booking lead time and reject closed shop dates.
            if (targetDate < DateTime.Today.AddDays(2) || await IsDateClosedAsync(targetDate))
            {
                return new List<int>();
            }

            var existingAppointments = await _context.Appointments
                .Where(a => a.AppointmentDate.Date == targetDate)
                .Select(a => new { a.BayNumber, a.StartHour, a.DurationHours })
                .ToListAsync();

            var availableHours = new List<int>();

            // Shop hours run from 9 (9:00 AM) through 16 (4:00 PM), closing at 17 (5:00 PM).
            for (int startHour = 9; startHour <= 16; startHour++)
            {
                if (startHour + durationHours > 17)
                {
                    continue;
                }

                int endHour = startHour + durationHours;

                // Count how many distinct bays have an overlapping appointment in [startHour, endHour).
                int occupiedBays = existingAppointments
                    .Where(a => a.StartHour < endHour && (a.StartHour + a.DurationHours) > startHour)
                    .Select(a => a.BayNumber)
                    .Distinct()
                    .Count();

                if (occupiedBays < 5)
                {
                    availableHours.Add(startHour);
                }
            }

            return availableHours;
        }

        /// <summary>
        /// Finds the lowest-numbered available service bay (1 through 5) for a given date, start hour, and duration.
        /// </summary>
        /// <param name="date">The requested appointment date.</param>
        /// <param name="startHour">The starting hour in 24-hour shop time (9 through 16).</param>
        /// <param name="durationHours">The duration of the appointment in hours.</param>
        /// <returns>The lowest open bay number (1–5), or <c>null</c> if all 5 bays are booked during that window.</returns>
        public async Task<int?> AssignLowestAvailableBayAsync(DateTime date, int startHour, int durationHours)
        {
            int endHour = startHour + durationHours;

            if (startHour < 9 || endHour > 17)
            {
                return null;
            }

            var targetDate = date.Date;

            var existingAppointments = await _context.Appointments
                .Where(a => a.AppointmentDate.Date == targetDate)
                .Select(a => new { a.BayNumber, a.StartHour, a.DurationHours })
                .ToListAsync();

            for (int bay = 1; bay <= 5; bay++)
            {
                bool hasConflict = existingAppointments.Any(a =>
                    a.BayNumber == bay &&
                    a.StartHour < endHour &&
                    (a.StartHour + a.DurationHours) > startHour);

                if (!hasConflict)
                {
                    return bay;
                }
            }

            return null;
        }

        /// <summary>
        /// Updates an appointment's duration within a database transaction and automatically shifts
        /// any overlapped appointments on the same bay to an open bay or the next available shop slot.
        /// </summary>
        /// <param name="appointmentId">The primary key of the appointment being resized.</param>
        /// <param name="newDurationHours">The requested duration in whole hours.</param>
        /// <returns>A <see cref="CascadeResizeResult"/> detailing the updated duration and any bumped appointments.</returns>
        public async Task<CascadeResizeResult> ExtendDurationWithCascadeAsync(int appointmentId, int newDurationHours)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            var target = await _context.Appointments
                .Include(a => a.ServiceCategory)
                .FirstOrDefaultAsync(a => a.AppointmentId == appointmentId);

            if (target == null)
            {
                return new CascadeResizeResult
                {
                    Success = false,
                    Message = "Appointment not found."
                };
            }

            // 1. Clamp duration between 1 and 8, ensuring it finishes by 5:00 PM (hour 17)
            int maxAllowedDuration = Math.Min(8, 17 - target.StartHour);
            int clampedDuration = Math.Clamp(newDurationHours, 1, Math.Max(1, maxAllowedDuration));

            // 2. Update the target appointment's duration and save so overlap queries reflect it
            target.DurationHours = clampedDuration;
            await _context.SaveChangesAsync();

            int targetEnd = target.StartHour + target.DurationHours;
            var bumpedAppointments = new List<Appointment>();

            // 3. Find all other appointments on the same date & bay overlapping [StartHour, StartHour + newDurationHours)
            var overlapped = await _context.Appointments
                .Include(a => a.ServiceCategory)
                .Where(a => a.AppointmentId != target.AppointmentId
                            && a.AppointmentDate == target.AppointmentDate
                            && a.BayNumber == target.BayNumber
                            && a.StartHour < targetEnd
                            && (a.StartHour + a.DurationHours) > target.StartHour)
                .OrderBy(a => a.StartHour)
                .ToListAsync();

            // 4. Relocate each overlapped appointment to an open bay or the next open time slot
            foreach (var appt in overlapped)
            {
                await RelocateAppointmentAsync(appt);
                await _context.SaveChangesAsync();
                bumpedAppointments.Add(appt);
            }

            // 5. Commit the transaction atomically
            await transaction.CommitAsync();

            return new CascadeResizeResult
            {
                Success = true,
                Message = bumpedAppointments.Count == 0
                    ? $"Updated duration to {clampedDuration} hr(s)."
                    : $"Updated duration to {clampedDuration} hr(s) and shifted {bumpedAppointments.Count} overlapping job(s).",
                UpdatedDurationHours = clampedDuration,
                BumpedAppointments = bumpedAppointments
            };
        }

        /// <summary>
        /// Finds the nearest open bay at the appointment's current time, or advances hour-by-hour
        /// across open workshop days until an uninterrupted bay block is available.
        /// </summary>
        /// <param name="appt">The displaced appointment to relocate.</param>
        private async Task RelocateAppointmentAsync(Appointment appt)
        {
            int duration = Math.Clamp(appt.DurationHours, 1, 8);
            int latestStartHour = 17 - duration;

            // First check other bays (1..5) at the exact same date and StartHour
            int? sameHourBay = await FindOpenBayForSlotAsync(appt.AppointmentDate, appt.StartHour, duration, appt.AppointmentId);
            if (sameHourBay.HasValue)
            {
                appt.BayNumber = sameHourBay.Value;
                return;
            }

            // Otherwise advance hour-by-hour across open shop days (Tue-Sat, skipping ClosedDates)
            DateTime searchDate = appt.AppointmentDate.Date;
            int searchHour = appt.StartHour + 1;

            while (true)
            {
                if (searchHour > latestStartHour || await IsWorkshopClosedOnDateAsync(searchDate))
                {
                    searchDate = searchDate.AddDays(1);
                    searchHour = 9;
                    continue;
                }

                int? openBay = await FindOpenBayForSlotAsync(searchDate, searchHour, duration, appt.AppointmentId);
                if (openBay.HasValue)
                {
                    appt.AppointmentDate = searchDate;
                    appt.StartHour = searchHour;
                    appt.BayNumber = openBay.Value;
                    return;
                }

                searchHour++;
            }
        }

        /// <summary>
        /// Returns the lowest bay number (1..5) free for the full [startHour, startHour + durationHours) block,
        /// excluding the appointment currently being moved.
        /// </summary>
        private async Task<int?> FindOpenBayForSlotAsync(DateTime date, int startHour, int durationHours, int excludeAppointmentId)
        {
            int endHour = startHour + durationHours;
            if (startHour < 9 || endHour > 17)
            {
                return null;
            }

            var dayAppointments = await _context.Appointments
                .Where(a => a.AppointmentDate == date.Date && a.AppointmentId != excludeAppointmentId)
                .Select(a => new { a.BayNumber, a.StartHour, a.DurationHours })
                .ToListAsync();

            for (int bay = 1; bay <= 5; bay++)
            {
                bool conflict = dayAppointments.Any(a =>
                    a.BayNumber == bay &&
                    a.StartHour < endHour &&
                    (a.StartHour + a.DurationHours) > startHour);

                if (!conflict)
                {
                    return bay;
                }
            }

            return null;
        }

        /// <summary>
        /// Checks whether the shop is closed on a given date due to Sunday/Monday closure or a ClosedDates entry.
        /// </summary>
        private async Task<bool> IsWorkshopClosedOnDateAsync(DateTime date)
        {
            if (date.DayOfWeek == DayOfWeek.Sunday || date.DayOfWeek == DayOfWeek.Monday)
            {
                return true;
            }

            return await _context.ClosedDates.AnyAsync(c => c.Date == date.Date);
        }
    }

    /// <summary>
    /// Represents the outcome of resizing an appointment, including any appointments shifted by cascade rules.
    /// </summary>
    public class CascadeResizeResult
    {
        /// <summary>
        /// Gets or sets a value indicating whether the target appointment was found and updated.
        /// </summary>
        public bool Success { get; set; }

        /// <summary>
        /// Gets or sets an optional status or error message.
        /// </summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the updated duration in hours applied to the primary appointment.
        /// </summary>
        public int UpdatedDurationHours { get; set; }

        /// <summary>
        /// Gets or sets the list of displaced appointments that were moved to another bay or time slot.
        /// </summary>
        public List<Appointment> BumpedAppointments { get; set; } = new();
    }
}
