using CinemaPOS.Api.Entities;
using CinemaPOS.Shared;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Data;

public static class SeedData
{
    // Việt Nam là UTC+7 quanh năm. DB lưu UTC, hiển thị thì cộng 7 giờ.
    public static readonly TimeSpan VnOffset = TimeSpan.FromHours(7);
    private static readonly DateTime SeasonStart = new(2026, 12, 1);
    private static readonly DateTime SeasonEnd = new(2027, 2, 1);
    // Giờ Việt Nam: 08:00, 10:30, 13:00, 15:30, 18:00, 20:30, 23:00.
    private static readonly int[] SlotMinutes = [480, 630, 780, 930, 1080, 1230, 1380];
    private const int CleaningMinutes = 15;

    public static async Task InitializeAsync(AppDbContext db)
    {
        // Tự áp dụng migration còn thiếu, rồi seed từng phần nếu phần đó còn trống
        // SQL Server chạy migration; SQLite (kiểm thử nghiệm thu tự động) tạo schema trực tiếp từ model
        if (db.Database.IsSqlServer()) await db.Database.MigrateAsync();
        else await db.Database.EnsureCreatedAsync();
        if (!await db.Regions.AnyAsync()) await SeedCinemaDataAsync(db);
        if (!await db.Employees.AnyAsync()) await SeedAccountsAsync(db);
        if (!await db.TicketTypes.AnyAsync()) await SeedPricesAsync(db);
        if (!await db.Products.AnyAsync()) await SeedProductsAsync(db);
        if (!await db.Orders.AnyAsync(o => o.OrderCode.StartsWith("DEMO-"))) await SeedDemoCinemasAsync(db);
        await SeedShowtimesAsync(db);
        if (!await db.BenefitCodes.AnyAsync()) await SeedBenefitsAsync(db);
    }

    private static async Task SeedCinemaDataAsync(AppDbContext db)
    {

        // 1 khu vực, 3 rạp: rạp 1 chạy POS thật, 2 rạp còn lại là DỮ LIỆU DEMO (mục 5 spec)
        var region = new Region { Name = "Khu vực Hà Nội" };
        var main = new Cinema { Code = "HN01", Name = "Bỏng Ngô Hà Đông", Address = "Hà Đông, Hà Nội", Region = region };
        var demo1 = new Cinema { Code = "HN02", Name = "Bỏng Ngô Cầu Giấy", Address = "Cầu Giấy, Hà Nội", IsDemo = true, Region = region };
        var demo2 = new Cinema { Code = "HN03", Name = "Bỏng Ngô Long Biên", Address = "Long Biên, Hà Nội", IsDemo = true, Region = region };
        db.Cinemas.AddRange(main, demo1, demo2);

        // 4 phòng cho rạp chính, mỗi phòng ghế A–H x 12; hàng H là ghế đôi
        for (int r = 1; r <= 4; r++)
        {
            var room = new Room { Name = $"Phòng {r}", Cinema = main };
            int coupleGroup = 1;
            foreach (var row in "ABCDEFGH")
            {
                for (int n = 1; n <= 12; n++)
                {
                    var seat = new Seat { Row = row.ToString(), Number = n };
                    if (row is 'E' or 'F' or 'G') seat.SeatType = "VIP";
                    if (row == 'H')
                    {
                        seat.SeatType = "Couple";
                        seat.CoupleGroup = coupleGroup;   // H1-H2 = nhóm 1, H3-H4 = nhóm 2...
                        if (n % 2 == 0) coupleGroup++;
                    }
                    room.Seats.Add(seat);
                }
            }
            main.Rooms.Add(room);
        }

        // Phim mẫu (tên tự đặt để demo)
        var movies = new List<Movie>
        {
            new() { Title = "Hành Tinh Bắp Rang", TrailerFileName = "hanh_tinh_bap_rang_trailer.mp4", DurationMinutes = 115, Format = "2D", AgeRating = "P" },
            new() { Title = "Đêm Không Ngủ", TrailerFileName = "dem_khong_ngu_trailer.mp4", DurationMinutes = 102, Format = "2D", AgeRating = "T18" },
            new() { Title = "Biệt Đội Ngân Hà", TrailerFileName = "biet_doi_ngan_ha_trailer.mp4", DurationMinutes = 128, Format = "3D", AgeRating = "T13" },
            new() { Title = "Mùa Hè Ở Phố Cổ", TrailerFileName = "mua_he_o_pho_co_trailer.mp4", DurationMinutes = 96, Format = "2D", AgeRating = "T13" },
            new() { Title = "Cuộc Đua Cuối Cùng", TrailerFileName = "cuoc_dua_cuoi_cung_trailer.mp4", DurationMinutes = 120, Format = "IMAX", AgeRating = "T16" },
        };
        db.Movies.AddRange(movies);
        await db.SaveChangesAsync();
    }

    private static async Task SeedShowtimesAsync(AppDbContext db)
    {
        var rooms = await db.Rooms.AsNoTracking().OrderBy(r => r.Id)
            .Select(r => new { r.Id, r.CinemaId, r.Cinema.Code }).ToListAsync();
        if (rooms.Count == 0) return;
        var movies = await db.Movies.AsNoTracking().Where(m => m.DurationMinutes > 0)
            .OrderBy(m => m.Id).ToListAsync();
        if (movies.Count == 0) return;

        var now = DateTime.UtcNow;
        var todayUtc = now.Add(VnOffset).Date - VnOffset;
        const int days = 42;
        var seasonStartUtc = SeasonStart - VnOffset;
        var seasonEndUtc = SeasonEnd - VnOffset;
        var lastSlotMinutes = SlotMinutes[^1] + movies.Max(m => m.DurationMinutes) + CleaningMinutes;
        var earliestEnd = now.AddMinutes(-CleaningMinutes);
        var lastEndUtc = todayUtc.AddDays(days - 1)
            .AddMinutes(lastSlotMinutes);
        var seasonEarliestEnd = seasonStartUtc.AddMinutes(-CleaningMinutes);
        var seasonLastEnd = seasonEndUtc.AddDays(-1).AddMinutes(lastSlotMinutes);
        var roomIds = rooms.Select(r => r.Id).ToArray();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var existing = await db.Showtimes.AsNoTracking().Where(s => roomIds.Contains(s.RoomId)
            && ((s.StartAt < lastEndUtc && s.EndAt > earliestEnd)
                || (s.StartAt < seasonLastEnd && s.EndAt > seasonEarliestEnd))).ToListAsync();
        var existingByRoom = existing.ToLookup(s => s.RoomId);
        var roomSchedules = rooms.ToDictionary(r => r.Id, r => existingByRoom[r.Id].ToList());
        var counts = existing.Where(s => s.StartAt >= seasonStartUtc && s.StartAt < seasonEndUtc)
            .GroupBy(s => (s.CinemaId, Day: (s.StartAt + VnOffset).Date, s.MovieId))
            .ToDictionary(g => g.Key, g => g.Count());

        bool TryAddShowtime(int cinemaId, int roomId, Movie movie, DateTime startUtc)
        {
            var endUtc = startUtc.AddMinutes(movie.DurationMinutes);
            var roomSchedule = roomSchedules[roomId];
            if (roomSchedule.Any(s => s.StartAt < endUtc.AddMinutes(CleaningMinutes)
                && s.EndAt > startUtc.AddMinutes(-CleaningMinutes))) return false;
            var showtime = new Showtime
            {
                CinemaId = cinemaId, RoomId = roomId, MovieId = movie.Id, StartAt = startUtc, EndAt = endUtc,
            };
            roomSchedule.Add(showtime);
            db.Showtimes.Add(showtime);
            return true;
        }

        var mainRooms = rooms.Where(r => r.Code == "HN01").ToArray();
        for (var day = 0; day < days; day++)
        {
            var dayUtc = todayUtc.AddDays(day);
            if (dayUtc >= seasonStartUtc && dayUtc < seasonEndUtc) continue;
            for (var slotIndex = 0; slotIndex < SlotMinutes.Length; slotIndex++)
            for (var roomIndex = 0; roomIndex < mainRooms.Length; roomIndex++)
            {
                var room = mainRooms[roomIndex];
                var movie = movies[(day * mainRooms.Length + slotIndex * mainRooms.Length + roomIndex) % movies.Count];
                var startUtc = dayUtc.AddMinutes(SlotMinutes[slotIndex]);
                if (startUtc > now) TryAddShowtime(room.CinemaId, room.Id, movie, startUtc);
            }
        }

        foreach (var cinema in rooms.GroupBy(r => r.CinemaId))
        for (var day = SeasonStart; day < SeasonEnd; day = day.AddDays(1))
        {
            var dayUtc = day - VnOffset;
            var slots = SlotMinutes.SelectMany(minute => cinema.Select(room => (RoomId: room.Id, Start: dayUtc.AddMinutes(minute)))).ToArray();
            var rounds = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 3 : 2;
            // Xếp đủ hai lượt trước khi thêm suất cuối tuần, rồi xoay thứ tự phim để chia đều phòng còn trống.
            for (var round = 1; round <= rounds; round++)
            for (var index = 0; index < movies.Count; index++)
            {
                var movie = movies[(index + (day - SeasonStart).Days) % movies.Count];
                var key = (cinema.Key, day, movie.Id);
                var count = counts.GetValueOrDefault(key);
                if (count >= round) continue;
                foreach (var slot in slots)
                {
                    if (!TryAddShowtime(cinema.Key, slot.RoomId, movie, slot.Start)) continue;
                    counts[key] = count + 1;
                    break;
                }
            }
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    // Tài khoản demo — mật khẩu đều là 123456
    private static async Task SeedAccountsAsync(AppDbContext db)
    {
        var region = await db.Regions.FirstAsync();
        var hn01 = await db.Cinemas.FirstAsync(c => c.Code == "HN01");
        var hn02 = await db.Cinemas.FirstAsync(c => c.Code == "HN02");
        var hash = BCrypt.Net.BCrypt.HashPassword("123456");

        var nv01 = new Employee { Code = "NV01", FullName = "Trần Minh Anh", JobTitle = "Nhân viên bán hàng",
            Role = Roles.Staff, Phone = "0900000001", PasswordHash = hash, CinemaId = hn01.Id };
        var nv02 = new Employee { Code = "NV02", FullName = "Lê Thu Hà", JobTitle = "Nhân viên bán hàng",
            Role = Roles.Staff, Phone = "0900000002", PasswordHash = hash, CinemaId = hn01.Id };
        var nv03 = new Employee { Code = "NV03", FullName = "Phạm Quốc Bảo", JobTitle = "Nhân viên bán hàng",
            Role = Roles.Staff, Phone = "0900000003", PasswordHash = hash, CinemaId = hn02.Id };   // rạp khác → test TC-01
        db.Employees.AddRange(
            nv01, nv02, nv03,
            new Employee { Code = "QLR01", FullName = "Nguyễn Hoàng Nam", JobTitle = "Trưởng rạp",
                Role = Roles.CinemaManager, Phone = "0900000010", PasswordHash = hash, CinemaId = hn01.Id },
            new Employee { Code = "QLKV01", FullName = "Đỗ Thị Lan", JobTitle = "Quản lý khu vực",
                Role = Roles.RegionManager, Phone = "0900000020", PasswordHash = hash, RegionId = region.Id });

        var pos01 = new PosTerminal { Code = "POS-01", Name = "Máy quầy 1", Counter = "Quầy vé 1", Cinema = hn01 };
        var pos02 = new PosTerminal { Code = "POS-02", Name = "Máy quầy 2", Counter = "Quầy bắp nước", Cinema = hn01 };
        var pos03 = new PosTerminal { Code = "POS-03", Name = "Máy quầy 3", Counter = "Quầy vé 2", Cinema = hn01,
            Status = TerminalStatus.Locked };                                                // máy bị khóa → test TC-01
        db.PosTerminals.AddRange(pos01, pos02, pos03);

        var now = DateTime.UtcNow;
        db.PosAccessGrants.AddRange(
            new PosAccessGrant { Terminal = pos01, Employee = nv01, ValidFromUtc = now.AddDays(-1), ValidToUtc = now.AddYears(1) },
            new PosAccessGrant { Terminal = pos02, Employee = nv01, ValidFromUtc = now.AddDays(-1), ValidToUtc = now.AddYears(1) },
            new PosAccessGrant { Terminal = pos02, Employee = nv02, ValidFromUtc = now.AddDays(-1), ValidToUtc = now.AddYears(1) },
            new PosAccessGrant { Terminal = pos03, Employee = nv01, ValidFromUtc = now.AddDays(-1), ValidToUtc = now.AddYears(1) });
            // NV02 không được cấp quyền POS-01 → test "chưa cấp quyền"

        await db.SaveChangesAsync();
    }

    // 5 loại vé + bảng giá mẫu (VNĐ) cho tất cả các rạp
    private static async Task SeedPricesAsync(AppDbContext db)
    {
        var adult = new TicketType { Code = "ADULT", Name = "Adult", SortOrder = 1 };
        var u22 = new TicketType { Code = "U22", Name = "U22", RequiresIdCheck = true, SortOrder = 2 };
        var child = new TicketType { Code = "CHILD", Name = "Children", RequiresIdCheck = true, SortOrder = 3 };
        var couple = new TicketType { Code = "COUPLE", Name = "Couple", IsCouple = true, SortOrder = 4 };
        var coupleU22 = new TicketType { Code = "COUPLE_U22", Name = "Couple U22", IsCouple = true, RequiresIdCheck = true, SortOrder = 5 };
        db.TicketTypes.AddRange(adult, u22, child, couple, coupleU22);
        await db.SaveChangesAsync();

        // Giá ngày thường; cuối tuần +15.000/ghế
        var weekday = new (TicketType Type, string Seat, decimal Price)[]
        {
            (adult, "Standard", 75000), (adult, "VIP", 85000),
            (u22, "Standard", 55000),   (u22, "VIP", 65000),
            (child, "Standard", 45000), (child, "VIP", 55000),
            (couple, "Couple", 160000), (coupleU22, "Couple", 120000),
        };

        foreach (var cinema in await db.Cinemas.ToListAsync())
        foreach (var (type, seat, price) in weekday)
        {
            db.TicketPrices.Add(new TicketPrice { CinemaId = cinema.Id, TicketTypeId = type.Id,
                SeatType = seat, DayType = DayTypes.Weekday, Price = price });
            db.TicketPrices.Add(new TicketPrice { CinemaId = cinema.Id, TicketTypeId = type.Id,
                SeatType = seat, DayType = DayTypes.Weekend, Price = price + (type.IsCouple ? 30000 : 15000) });
        }
        await db.SaveChangesAsync();
    }

    // Sản phẩm bắp nước + combo + tồn kho mẫu cho rạp HN01
    private static async Task SeedProductsAsync(AppDbContext db)
    {
        Product P(string code, string name, string cat, decimal price, int order) =>
            new() { Code = code, Name = name, Category = cat, Price = price, SortOrder = order };

        var bapM = P("BAP-M", "Bắp ngọt M", ProductCategories.Popcorn, 55000, 1);
        var bapL = P("BAP-L", "Bắp ngọt L", ProductCategories.Popcorn, 65000, 2);
        var bapPm = P("BAP-PM", "Bắp phô mai L", ProductCategories.Popcorn, 75000, 3);
        var cocaM = P("COCA-M", "Coca M", ProductCategories.Drink, 35000, 10);
        var cocaL = P("COCA-L", "Coca L", ProductCategories.Drink, 42000, 11);
        var sprite = P("SPRITE-M", "Sprite M", ProductCategories.Drink, 35000, 12);
        var nuoc = P("NUOC-SUOI", "Nước suối", ProductCategories.Drink, 20000, 13);
        var snack = P("SNACK-KT", "Snack khoai tây", ProductCategories.Snack, 30000, 20);
        var xx = P("XUC-XICH", "Xúc xích nướng", ProductCategories.Snack, 40000, 21);
        var ly = P("LY-LUU-NIEM", "Ly lưu niệm", ProductCategories.Gift, 120000, 30);
        var mockhoa = P("MOC-KHOA", "Móc khóa phim", ProductCategories.Gift, 60000, 31);
        db.Products.AddRange(bapM, bapL, bapPm, cocaM, cocaL, sprite, nuoc, snack, xx, ly, mockhoa);
        await db.SaveChangesAsync();

        var solo = P("COMBO-SOLO", "Combo Solo", ProductCategories.Combo, 85000, 40);
        solo.IsCombo = true;
        solo.ComboItems.Add(new ComboItem { ProductId = bapM.Id, Quantity = 1 });
        solo.ComboItems.Add(new ComboItem { ProductId = cocaM.Id, Quantity = 1 });

        var couple = P("COMBO-COUPLE", "Combo Couple", ProductCategories.Combo, 125000, 41);
        couple.IsCombo = true;
        couple.ComboItems.Add(new ComboItem { ProductId = bapL.Id, Quantity = 1 });
        couple.ComboItems.Add(new ComboItem { ProductId = cocaM.Id, Quantity = 2 });

        var family = P("COMBO-FAMILY", "Combo Gia đình", ProductCategories.Combo, 199000, 42);
        family.IsCombo = true;
        family.ComboItems.Add(new ComboItem { ProductId = bapL.Id, Quantity = 2 });
        family.ComboItems.Add(new ComboItem { ProductId = cocaL.Id, Quantity = 3 });
        family.ComboItems.Add(new ComboItem { ProductId = snack.Id, Quantity = 1 });
        db.Products.AddRange(solo, couple, family);

        // Tồn kho rạp HN01; ly lưu niệm đã hết, xúc xích sắp hết để thử cảnh báo
        var hn01 = await db.Cinemas.FirstAsync(c => c.Code == "HN01");
        var qty = new Dictionary<Product, int>
        {
            [bapM] = 120, [bapL] = 80, [bapPm] = 40, [cocaM] = 200, [cocaL] = 100, [sprite] = 60,
            [nuoc] = 150, [snack] = 50, [xx] = 5, [ly] = 0, [mockhoa] = 25,
        };
        foreach (var (p, q) in qty)
            db.ProductStocks.Add(new ProductStock { CinemaId = hn01.Id, ProductId = p.Id, Quantity = q });

        await db.SaveChangesAsync();
    }

    // DỮ LIỆU DEMO cho 2 rạp HN02, HN03 (mục 5 spec): phòng, trưởng rạp, máy POS và doanh thu 14 ngày
    // để màn hình Quản lý khu vực có số liệu so sánh. Đơn có mã bắt đầu "DEMO-".
    private static async Task SeedDemoCinemasAsync(AppDbContext db)
    {
        var hash = BCrypt.Net.BCrypt.HashPassword("123456");
        var demos = await db.Cinemas.Where(c => c.IsDemo).OrderBy(c => c.Code).ToListAsync();
        var rnd = new Random(2026);   // cố định để lần nào seed cũng ra cùng số liệu
        int n = 2;

        foreach (var c in demos)
        {
            if (!await db.Rooms.AnyAsync(r => r.CinemaId == c.Id))
                for (int r = 1; r <= (c.Code == "HN02" ? 3 : 2); r++)
                    db.Rooms.Add(new Room { Name = $"Phòng {r}", CinemaId = c.Id });

            var code = $"QLR0{n++}";
            var mgr = await db.Employees.FirstOrDefaultAsync(e => e.Code == code);
            if (mgr is null)
            {
                mgr = new Employee { Code = code, FullName = c.Code == "HN02" ? "Vũ Thị Mai" : "Hoàng Văn Tùng",
                    JobTitle = "Trưởng rạp", Role = Roles.CinemaManager, Phone = $"09000000{n}0",
                    PasswordHash = hash, CinemaId = c.Id };
                db.Employees.Add(mgr);
            }
            var term = new PosTerminal { Code = $"POS-{c.Code}-01", Name = "Máy quầy 1", Counter = "Quầy vé 1", CinemaId = c.Id };
            db.PosTerminals.Add(term);
            await db.SaveChangesAsync();

            var today = CinemaPOS.Api.Services.CheckoutService.BusinessDateOf(DateTime.UtcNow);
            for (int d = 13; d >= 0; d--)
            {
                var day = today.AddDays(-d);
                int orders = rnd.Next(18, 45);
                for (int i = 0; i < orders; i++)
                {
                    decimal ticket = rnd.Next(1, 4) * 75000m;
                    decimal product = rnd.Next(0, 3) == 0 ? 0 : rnd.Next(1, 3) * 85000m;
                    var created = day.ToDateTime(new TimeOnly(rnd.Next(9, 22), rnd.Next(0, 60))) - VnOffset;
                    var o = new Order
                    {
                        OrderCode = $"DEMO-{c.Code}-{day:yyMMdd}-{i:000}", IdempotencyKey = Guid.NewGuid(),
                        CinemaId = c.Id, TerminalId = term.Id, EmployeeId = mgr.Id, BusinessDate = day,
                        TicketAmount = ticket, ProductAmount = product,
                        GrossAmount = ticket + product, NetAmount = ticket + product,
                        CreatedAtUtc = DateTime.SpecifyKind(created, DateTimeKind.Utc),
                    };
                    o.Items.Add(new OrderItem { Kind = OrderItemKind.Ticket, Description = "Vé (dữ liệu demo)",
                        Quantity = 1, UnitPrice = ticket, LineTotal = ticket });
                    if (product > 0)
                        o.Items.Add(new OrderItem { Kind = OrderItemKind.Product, Description = "Bắp nước (dữ liệu demo)",
                            Quantity = 1, UnitPrice = product, LineTotal = product });
                    o.Payments.Add(new Payment { Method = PaymentMethods.Cash, Amount = o.NetAmount,
                        CashReceived = o.NetAmount, ChangeAmount = 0, CreatedAtUtc = o.CreatedAtUtc });
                    db.Orders.Add(o);
                }
            }
            await db.SaveChangesAsync();
        }
    }

    // Thành viên, mã ưu đãi và Gift Card mẫu — có cả mã hết hạn / hết lượt để test TC-08
    private static async Task SeedBenefitsAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;
        db.Members.AddRange(
            new Member { Code = "TV0001", FullName = "Nguyễn Văn An", Phone = "0912345678", Points = 120, CreatedAtUtc = now },
            new Member { Code = "TV0002", FullName = "Trần Thị Bình", Phone = "0987654321", Email = "binh@example.com", Points = 40, CreatedAtUtc = now });

        var adult = await db.TicketTypes.FirstAsync(t => t.Code == "ADULT");
        var bapM = await db.Products.FirstAsync(p => p.Code == "BAP-M");
        var nv01 = await db.Employees.FirstAsync(e => e.Code == "NV01");
        DateTime from = now.AddDays(-30), to = now.AddDays(90);

        BenefitCode B(string code, string type, string name, string kind, decimal value, string target) =>
            new() { Code = code, BenefitType = type, Name = name, DiscountKind = kind, Value = value,
                    AppliesTo = target, ValidFromUtc = from, ValidToUtc = to };

        var km20 = B("KM20VE", BenefitTypes.Coupon, "Giảm 20% tiền vé", DiscountKinds.Percent, 20, BenefitTargets.Ticket);
        km20.MaxDiscount = 60000; km20.MaxUses = 500;

        var bapFree = B("BAPFREE", BenefitTypes.Coupon, "Tặng 1 bắp ngọt M", DiscountKinds.FreeItem, 0, BenefitTargets.Product);
        bapFree.ProductId = bapM.Id; bapFree.MaxUses = 200;

        var vcAdult = B("VCADULT01", BenefitTypes.Voucher, "Đổi 1 vé Adult", DiscountKinds.FreeItem, 0, BenefitTargets.Ticket);
        vcAdult.TicketTypeId = adult.Id; vcAdult.MaxUses = 1;

        var vc50 = B("VC50K", BenefitTypes.Voucher, "Giảm 50.000 cho đơn từ 150.000", DiscountKinds.Amount, 50000, BenefitTargets.Order);
        vc50.MinOrderAmount = 150000; vc50.MaxUses = 1;

        var expired = B("KMHETHAN", BenefitTypes.Coupon, "Giảm 10% (đã hết hạn)", DiscountKinds.Percent, 10, BenefitTargets.Order);
        expired.ValidFromUtc = now.AddDays(-60); expired.ValidToUtc = now.AddDays(-1);

        var used = B("VCDADUNG", BenefitTypes.Voucher, "Giảm 30.000 (đã dùng)", DiscountKinds.Amount, 30000, BenefitTargets.Order);
        used.MaxUses = 1; used.UsedCount = 1;

        var pp = B("PP-NV01", BenefitTypes.PPCard, "PP-Card nhân viên: giảm 15% bắp nước", DiscountKinds.Percent, 15, BenefitTargets.Product);
        pp.EmployeeId = nv01.Id; pp.MaxUsesPerDay = 2;

        db.BenefitCodes.AddRange(km20, bapFree, vcAdult, vc50, expired, used, pp);

        db.GiftCards.AddRange(
            new GiftCard { Code = "GC500K", InitialValue = 500000, Balance = 500000, ExpiresAtUtc = now.AddYears(1) },
            new GiftCard { Code = "GC100K", InitialValue = 100000, Balance = 100000, ExpiresAtUtc = now.AddYears(1) },
            new GiftCard { Code = "GCHETHAN", InitialValue = 200000, Balance = 200000, ExpiresAtUtc = now.AddDays(-1) });

        await db.SaveChangesAsync();
    }
}
