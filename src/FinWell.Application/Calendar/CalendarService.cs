using FinWell.Application.Abstractions;
using FinWell.Application.Common;
using FinWell.Application.Model;
using FinWell.Domain.Calendar;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Calendar;

public sealed record HolidayRequest(DateOnly Date, string Name, bool AppliesToBanking = true, bool AppliesToLabor = true);

public sealed record HolidayDto(Guid? Id, DateOnly Date, string Name, bool AppliesToBanking, bool AppliesToLabor, bool National);

/// <summary>National holidays plus state/municipal ones configured by the user; banking and labor calendars differ.</summary>
public sealed class CalendarService(IFinWellDb db)
{
    public async Task<HashSet<DateOnly>> HolidaysAsync(CalendarKind kind, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var set = BrazilianCalendar.NationalHolidays(from.AddYears(-1), to.AddYears(1), kind);
        var custom = await db.Holidays.AsNoTracking()
            .Where(h => h.Date >= from.AddYears(-1) && h.Date <= to.AddYears(1)
                        && (kind == CalendarKind.Banking ? h.AppliesToBanking : h.AppliesToLabor))
            .Select(h => h.Date).ToListAsync(ct);
        set.UnionWith(custom);
        return set;
    }

    public async Task<IReadOnlyList<HolidayDto>> ListAsync(int year, CancellationToken ct = default)
    {
        var banking = BrazilianCalendar.NationalHolidays(year, CalendarKind.Banking).ToHashSet();
        var labor = BrazilianCalendar.NationalHolidays(year, CalendarKind.Labor).ToHashSet();
        var national = banking.Select(d => new HolidayDto(null, d, "Feriado nacional", true, labor.Contains(d), true));
        var custom = (await db.Holidays.AsNoTracking().Where(h => h.Date.Year == year).ToListAsync(ct))
            .Select(h => new HolidayDto(h.Id, h.Date, h.Name, h.AppliesToBanking, h.AppliesToLabor, false));
        return national.Concat(custom).OrderBy(h => h.Date).ToList();
    }

    public async Task<HolidayDto> AddAsync(HolidayRequest req, CancellationToken ct = default)
    {
        var holiday = new Holiday { Date = req.Date, Name = Guard.Text(req.Name, "Nome", 120), AppliesToBanking = req.AppliesToBanking, AppliesToLabor = req.AppliesToLabor };
        db.Holidays.Add(holiday);
        await db.SaveChangesAsync(ct);
        return new HolidayDto(holiday.Id, holiday.Date, holiday.Name, holiday.AppliesToBanking, holiday.AppliesToLabor, false);
    }

    public async Task RemoveAsync(Guid id, CancellationToken ct = default)
    {
        var holiday = await db.Holidays.FirstOrDefaultAsync(h => h.Id == id, ct) ?? throw AppException.NotFound("Feriado");
        db.Holidays.Remove(holiday);
        await db.SaveChangesAsync(ct);
    }
}
