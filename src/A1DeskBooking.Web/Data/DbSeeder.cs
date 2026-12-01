using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace A1DeskBooking.Web.Data;

public static class DbSeeder
{
    public const string AdminEmail = "ivan.ivanov@a1desk.test";
    public const string AdminPassword = "Admin123!";
    public const string EmployeePassword = "Parola123!";

    private record ZoneSeed(string Code, string Name, string Description, string[] Layout, string? UnavailableDesk = null);

    public static async Task SeedAsync(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
        var time = sp.GetRequiredService<SofiaTime>();

        foreach (var r in new[] { RoleNames.Admin, RoleNames.Employee })
            if (!await roles.RoleExistsAsync(r))
                await roles.CreateAsync(new IdentityRole(r));

        if (await db.Offices.AnyAsync()) return;

        // ---------- Офиси, етажи, зони, бюра ----------
        var sofia = new Office
        {
            Name = "София – Централен офис", ShortName = "София ЦО", City = "София",
            Address = "бул. Цариградско шосе 115Е", WorkdayStart = new(9, 0), WorkdayEnd = new(18, 0)
        };
        var plovdiv = new Office
        {
            Name = "Пловдив – регионален офис", ShortName = "Пловдив", City = "Пловдив",
            Address = "бул. Марица 154А", WorkdayStart = new(8, 30), WorkdayEnd = new(17, 30)
        };
        db.Offices.AddRange(sofia, plovdiv);

        AddFloor(sofia, 2, "Етаж 2",
            new ZoneSeed("2A", "Обслужване на клиенти", "Открита зона близо до асансьорите, подходяща за екипна работа.", new[]
            {
                "D D D D D",
                "D D Q Q D",
                "D D D D D",
                "P D D D K",
            }),
            new ZoneSeed("2B", "Финанси и счетоводство", "По-тиха зона с шкафове за документи.", new[]
            {
                "D D D D S",
                "D D D D S",
                "D C C D D",
                "D D D D D",
            }, UnavailableDesk: "2B-6"));

        AddFloor(sofia, 3, "Етаж 3",
            new ZoneSeed("3A", "Развойна дейност", "Зона за софтуерни екипи с бърз достъп до конферентната зала.", new[]
            {
                "D D D D D",
                "D C C C D",
                "D D D D D",
                "D D D D K",
            }),
            new ZoneSeed("3B", "Маркетинг и продажби", "Динамична зона за срещи и съвместна работа.", new[]
            {
                "D D D D D",
                "D D K D D",
                "D D D D D",
                "Q Q D D P",
            }),
            new ZoneSeed("3C", "Тиха зона", "Зона за концентрирана работа – без разговори по телефона.", new[]
            {
                "D D D D D",
                "D D D D D",
                "K D D D D",
            }, UnavailableDesk: "3C-4"));

        AddFloor(plovdiv, 2, "Етаж 2",
            new ZoneSeed("2A", "Общ офис", "Основната работна зона на регионалния офис.", new[]
            {
                "D D D D D",
                "D C C D D",
                "D D D D K",
            }));

        await db.SaveChangesAsync();

        // ---------- Потребители ----------
        var allDesks = await db.Desks.Include(d => d.Zone).ThenInclude(z => z.Floor).ThenInclude(f => f.Office).ToListAsync();
        Desk DeskBy(string officeShort, string number) =>
            allDesks.First(d => d.Zone.Floor.Office.ShortName == officeShort && d.Number == number);

        var nowUtc = time.UtcNow;
        var people = new (string Name, string Email, string Dept, string Phone, UserStatus Status, bool Admin, string? FavDesk, string Office)[]
        {
            ("Иван Иванов", AdminEmail, "Софтуерна разработка (IT)", "+359 88 123 4567", UserStatus.Active, true, "304", "София ЦО"),
            ("Мария Петрова", "maria.petrova@a1desk.test", "Маркетинг и продажби", "+359 88 234 5678", UserStatus.Active, false, "318", "София ЦО"),
            ("Георги Георгиев", "georgi.georgiev@a1desk.test", "Човешки ресурси", "+359 88 345 6789", UserStatus.Active, false, "203", "София ЦО"),
            ("Николай Димитров", "nikolay.dimitrov@a1desk.test", "Софтуерна разработка (IT)", "+359 87 111 2233", UserStatus.Active, false, "307", "София ЦО"),
            ("Десислава Колева", "desislava.koleva@a1desk.test", "Софтуерна разработка (IT)", "+359 87 222 3344", UserStatus.Active, false, "311", "София ЦО"),
            ("Стефан Николов", "stefan.nikolov@a1desk.test", "Обслужване на клиенти", "+359 89 333 4455", UserStatus.Active, false, "205", "София ЦО"),
            ("Виктория Ангелова", "viktoria.angelova@a1desk.test", "Финанси и счетоводство", "+359 89 444 5566", UserStatus.Active, false, "219", "София ЦО"),
            ("Калоян Пеев", "kaloyan.peev@a1desk.test", "Маркетинг и продажби", "+359 88 555 6677", UserStatus.Active, false, "321", "София ЦО"),
            ("Радослава Илиева", "radoslava.ilieva@a1desk.test", "Анализ на данни", "+359 87 666 7788", UserStatus.Active, false, "334", "София ЦО"),
            ("Мартин Христов", "martin.hristov@a1desk.test", "Обслужване на клиенти", "+359 89 777 8899", UserStatus.Active, false, "209", "София ЦО"),
            ("Йордан Василев", "yordan.vasilev@a1desk.test", "Продажби – регион Пловдив", "+359 88 888 9900", UserStatus.Active, false, "203", "Пловдив"),
            ("Надежда Маринова", "nadezhda.marinova@a1desk.test", "Човешки ресурси", "+359 87 999 0011", UserStatus.Active, false, "206", "Пловдив"),
            ("Елена Тодорова", "elena.todorova@a1desk.test", "Финанси и счетоводство", "+359 88 121 3141", UserStatus.Pending, false, null, "София ЦО"),
            ("Борислав Тонев", "borislav.tonev@a1desk.test", "Софтуерна разработка (IT)", "+359 87 515 1617", UserStatus.Pending, false, null, "София ЦО"),
            ("Петър Стоянов", "petar.stoyanov@a1desk.test", "Логистика", "+359 89 181 9202", UserStatus.Blocked, false, null, "София ЦО"),
        };

        var created = new List<(ApplicationUser User, Desk? Fav)>();
        var idx = 0;
        foreach (var p in people)
        {
            var fav = p.FavDesk is null ? null : DeskBy(p.Office, p.FavDesk);
            var u = new ApplicationUser
            {
                UserName = p.Email, Email = p.Email, EmailConfirmed = true, FullName = p.Name, Department = p.Dept,
                PhoneNumber = p.Phone, Status = p.Status,
                CreatedAtUtc = nowUtc.AddDays(p.Status == UserStatus.Pending ? -(idx % 3) : -200 + idx * 3),
                FavoriteDeskId = fav?.Id, FavoriteZoneId = fav?.ZoneId, FavoriteFloorId = fav?.Zone.FloorId,
                NotifyWeeklyReport = idx % 2 == 0
            };
            var res = await users.CreateAsync(u, p.Admin ? AdminPassword : EmployeePassword);
            if (!res.Succeeded) throw new InvalidOperationException(string.Join("; ", res.Errors.Select(e => e.Description)));
            await users.AddToRoleAsync(u, RoleNames.Employee);
            if (p.Admin) await users.AddToRoleAsync(u, RoleNames.Admin);
            created.Add((u, fav));
            idx++;
        }

        // ---------- Резервации (детерминирани, спрямо текущата дата) ----------
        var rnd = new Random(2026);
        var now = time.Now;
        var today = time.Today;
        var nowTime = TimeOnly.FromDateTime(now);
        var takenDesk = new HashSet<(int, DateOnly)>();
        var takenUser = new HashSet<(string, DateOnly)>();
        var bookings = new List<Booking>();
        var active = created.Where(c => c.User.Status == UserStatus.Active && c.Fav is not null).ToList();

        bool TryAdd(ApplicationUser u, Desk desk, DateOnly date, BookingStatus status, CancelReason reason = CancelReason.None, string? note = null)
        {
            var office = desk.Zone.Floor.Office;
            if (!office.OpenOnWeekends && date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return false;
            if (!desk.IsAvailable && date >= today) return false;
            var isActive = status != BookingStatus.Cancelled;
            if (isActive && (takenDesk.Contains((desk.Id, date)) || takenUser.Contains((u.Id, date)))) return false;
            if (isActive) { takenDesk.Add((desk.Id, date)); takenUser.Add((u.Id, date)); }
            var start = office.WorkdayStart;
            var createdAt = SofiaTime.ToUtc(date.AddDays(-rnd.Next(2, 12)), new TimeOnly(rnd.Next(8, 18), rnd.Next(0, 60)));
            if (createdAt > nowUtc) createdAt = nowUtc.AddHours(-rnd.Next(1, 48));
            bookings.Add(new Booking
            {
                UserId = u.Id, DeskId = desk.Id, Date = date, StartTime = start, EndTime = office.WorkdayEnd,
                Status = status, CancelReason = reason, Note = note, CreatedAtUtc = createdAt,
                CheckedInAtUtc = status == BookingStatus.CheckedIn ? SofiaTime.ToUtc(date, new TimeOnly(7 + rnd.Next(0, 3), rnd.Next(0, 60))) : null,
                CancelledAtUtc = reason switch
                {
                    CancelReason.NoCheckIn => SofiaTime.ToUtc(date, BookingRules.CheckInCloses),
                    CancelReason.ByUser => SofiaTime.ToUtc(date.AddDays(-1), new TimeOnly(16, 20)),
                    _ => null
                }
            });
            return true;
        }

        Desk PickDesk(Desk fav)
        {
            if (rnd.NextDouble() < 0.6 && fav.IsAvailable) return fav;
            var sameZone = allDesks.Where(d => d.ZoneId == fav.ZoneId && d.IsAvailable).ToList();
            return sameZone[rnd.Next(sameZone.Count)];
        }

        // Минали дни – чекирани посещения и няколко автоматично анулирани
        for (var d = today.AddDays(-35); d < today; d = d.AddDays(1))
            foreach (var (u, fav) in active)
                if (rnd.NextDouble() < 0.55)
                {
                    var roll = rnd.NextDouble();
                    if (roll < 0.82) TryAdd(u, PickDesk(fav!), d, BookingStatus.CheckedIn);
                    else if (roll < 0.93) TryAdd(u, PickDesk(fav!), d, BookingStatus.Cancelled, CancelReason.NoCheckIn);
                    else TryAdd(u, PickDesk(fav!), d, BookingStatus.Cancelled, CancelReason.ByUser);
                }

        // Днес – състоянието съответства на текущия час
        foreach (var (u, fav) in active.Where((_, i) => i % 2 == 0))
        {
            if (nowTime < BookingRules.CheckInOpens) TryAdd(u, PickDesk(fav!), today, BookingStatus.Confirmed);
            else if (nowTime < BookingRules.CheckInCloses)
                TryAdd(u, PickDesk(fav!), today, rnd.NextDouble() < 0.6 ? BookingStatus.CheckedIn : BookingStatus.Confirmed);
            else if (rnd.NextDouble() < 0.85) TryAdd(u, PickDesk(fav!), today, BookingStatus.CheckedIn);
            else TryAdd(u, PickDesk(fav!), today, BookingStatus.Cancelled, CancelReason.NoCheckIn);
        }

        // Бъдещи – потвърдени
        for (var d = today.AddDays(1); d <= today.AddDays(18); d = d.AddDays(1))
            foreach (var (u, fav) in active)
                if (rnd.NextDouble() < 0.33)
                    TryAdd(u, PickDesk(fav!), d, BookingStatus.Confirmed);

        // Гарантирани предстоящи резервации за тестовите профили
        var ivan = created[0];
        var maria = created[1];
        var futureDays = Enumerable.Range(1, 20).Select(i => today.AddDays(i))
            .Where(d => d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday).ToList();
        foreach (var d in futureDays.Take(2))
        {
            if (!takenUser.Contains((ivan.User.Id, d)))
                TryAdd(ivan.User, takenDesk.Contains((ivan.Fav!.Id, d)) ? DeskBy("София ЦО", "305") : ivan.Fav!, d, BookingStatus.Confirmed,
                    note: d == futureDays[0] ? "Нужен ми е допълнителен HDMI кабел." : null);
        }
        if (!takenUser.Contains((maria.User.Id, futureDays[2])))
            TryAdd(maria.User, takenDesk.Contains((maria.Fav!.Id, futureDays[2])) ? DeskBy("София ЦО", "320") : maria.Fav!, futureDays[2], BookingStatus.Confirmed);

        db.Bookings.AddRange(bookings.OrderBy(b => b.Date).ThenBy(b => b.CreatedAtUtc));

        // ---------- Одитна следа ----------
        var elena = created.First(c => c.User.Email!.StartsWith("elena")).User;
        var borislav = created.First(c => c.User.Email!.StartsWith("borislav")).User;
        var petar = created.First(c => c.User.Email!.StartsWith("petar")).User;
        db.AuditEntries.AddRange(
            new AuditEntry { TimestampUtc = nowUtc.AddDays(-12), Category = AuditCategory.Admin, ActorUserId = ivan.User.Id, ActorName = ivan.User.FullName, Action = "Блокиран профил", Details = $"{petar.FullName} ({petar.Email}) – напуснал компанията", Level = AuditLevel.Warning },
            new AuditEntry { TimestampUtc = nowUtc.AddDays(-3), Category = AuditCategory.Admin, ActorUserId = ivan.User.Id, ActorName = ivan.User.FullName, Action = "Бюро маркирано като недостъпно", Details = "", Level = AuditLevel.Warning },
            new AuditEntry { TimestampUtc = nowUtc.AddDays(-1), Category = AuditCategory.Auth, ActorUserId = borislav.Id, ActorName = borislav.FullName, Action = "Нова регистрация", Details = $"{borislav.Email} – очаква одобрение" },
            new AuditEntry { TimestampUtc = nowUtc.AddHours(-2), Category = AuditCategory.Auth, ActorUserId = elena.Id, ActorName = elena.FullName, Action = "Нова регистрация", Details = $"{elena.Email} – очаква одобрение" },
            new AuditEntry { TimestampUtc = nowUtc.AddMinutes(-1), Category = AuditCategory.System, ActorName = "Система", Action = "Начални данни", Details = $"Създадени {allDesks.Count} бюра, {created.Count} профила и {bookings.Count} резервации." });

        await db.SaveChangesAsync();

        // Описанието на недостъпните бюра в одита да съвпада с реалния номер
        var unavailable = await db.Desks.Where(d => !d.IsAvailable).Include(d => d.Zone).ToListAsync();
        var entry = await db.AuditEntries.FirstAsync(a => a.Action == "Бюро маркирано като недостъпно");
        var d3c = unavailable.FirstOrDefault(d => d.Zone.Code == "3C");
        if (d3c is not null) entry.Details = $"Бюро {d3c.Number} (зона 3C) – {d3c.UnavailableReason}";
        await db.SaveChangesAsync();
    }

    private static void AddFloor(Office office, int number, string name, params ZoneSeed[] zones)
    {
        var floor = new Floor { Number = number, Name = name, Office = office };
        office.Floors.Add(floor);
        var deskNo = number * 100 + 1;
        string[] monitors = { "27\" Dell UltraSharp 4K", "24\" Dell Full HD", "2x 24\" Dell Full HD", "34\" LG UltraWide" };
        string[] chairs = { "Herman Miller Aeron", "Steelcase Series 1", "Ергономичен стол с опора за кръста" };
        var global = 0;

        foreach (var zs in zones)
        {
            var zone = new Zone
            {
                Code = zs.Code, Name = zs.Name, Description = zs.Description, Floor = floor,
                GridRows = zs.Layout.Length, GridColumns = zs.Layout.Max(l => l.Split(' ').Length)
            };
            floor.Zones.Add(zone);
            var inZone = 0;
            for (var r = 0; r < zs.Layout.Length; r++)
            {
                var cells = zs.Layout[r].Split(' ');
                for (var c = 0; c < cells.Length; c++)
                {
                    var t = cells[c];
                    if (t == "D")
                    {
                        inZone++;
                        global++;
                        var hasMonitor = global % 6 != 0;
                        var window = r == 0;
                        var desk = new Desk
                        {
                            Zone = zone, Number = deskNo.ToString(), Row = r + 1, Col = c + 1,
                            Title = window ? "До прозореца" : c == 0 || c == cells.Length - 1 ? "Крайно място" : "Стандартно място",
                            NearWindow = window,
                            HasMonitor = hasMonitor,
                            MonitorDetails = hasMonitor ? monitors[global % monitors.Length] : "",
                            HasDockingUsbC = global % 3 != 1,
                            IsAdjustable = global % 4 == 0,
                            ChairDetails = chairs[global % chairs.Length],
                            PowerDetails = global % 2 == 0 ? "2x Шуко + 2x USB-A на бюрото" : "2x Шуко в кабелния канал",
                            NetworkDetails = "Гигабитов LAN + Wi-Fi 6",
                        };
                        desk.Description = $"{(window ? "Светло работно място до прозореца" : "Работно място")} в зона „{zone.Name}“. " +
                                           (desk.IsAdjustable ? "Бюрото е с електрическа регулация на височината. " : "") +
                                           (desk.HasDockingUsbC ? "Свържете лаптопа с един USB-C кабел към докинг станцията." : "Лаптопът се свързва директно към монитора (HDMI).");
                        if (zs.UnavailableDesk == $"{zs.Code}-{inZone}")
                        {
                            desk.IsAvailable = false;
                            desk.UnavailableReason = "Ремонт на захранването";
                        }
                        zone.Desks.Add(desk);
                        deskNo++;
                    }
                    else if (t != "." && (c == 0 || cells[c - 1] != t))
                    {
                        var span = 1;
                        while (c + span < cells.Length && cells[c + span] == t) span++;
                        var (type, label) = t switch
                        {
                            "C" => (MapFeatureType.ConferenceRoom, "Конферентна зала"),
                            "K" => (MapFeatureType.Column, "Колона"),
                            "Q" => (MapFeatureType.Kitchen, "Кухненски кът"),
                            "P" => (MapFeatureType.Printer, "Принтер"),
                            _ => (MapFeatureType.Storage, "Шкафове"),
                        };
                        zone.Features.Add(new MapFeature { Type = type, Label = label, Row = r + 1, Col = c + 1, ColSpan = span });
                    }
                }
            }
        }
    }
}
