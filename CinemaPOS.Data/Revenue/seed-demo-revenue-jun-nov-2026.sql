-- Doanh thu mẫu HN02 và HN03 trong sáu tháng trọn vẹn từ 06/2026 đến 11/2026.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
SET DATEFIRST 1;

DECLARE @Start date = '20260601', @EndExclusive date = '20261201';
DECLARE @MonthlyProfile table (MonthNo int PRIMARY KEY, CauGiay int, LongBien int);
INSERT @MonthlyProfile VALUES (6, 24, 20), (7, 28, 23), (8, 25, 21),
    (9, 22, 22), (10, 29, 24), (11, 32, 26);

DECLARE @Sites table (CinemaId int PRIMARY KEY, Code nvarchar(20), TerminalId int, EmployeeId int);
DECLARE @Menu table (Choice int PRIMARY KEY, ProductId int, Name nvarchar(200), UnitPrice decimal(18, 0));
DECLARE @Added table (Id int PRIMARY KEY, OrderCode nvarchar(60));

BEGIN TRANSACTION;

INSERT @Sites
SELECT c.Id, c.Code, t.Id, e.Id
FROM dbo.Cinemas AS c
JOIN dbo.PosTerminals AS t ON t.CinemaId = c.Id AND t.Code = CONCAT(N'POS-', c.Code, N'-01')
JOIN dbo.Employees AS e ON e.CinemaId = c.Id AND e.Code = CASE c.Code WHEN N'HN02' THEN N'QLR02' ELSE N'QLR03' END
WHERE c.IsDemo = 1 AND c.Code IN (N'HN02', N'HN03');

INSERT @Menu
SELECT choice.Id, p.Id, p.Name, p.Price
FROM (VALUES (1, N'BAP-M'), (2, N'COCA-M'), (3, N'COMBO-SOLO'), (4, N'COMBO-COUPLE')) AS choice (Id, Code)
JOIN dbo.Products AS p ON p.Code = choice.Code;

IF (SELECT COUNT(*) FROM @Sites) <> 2 OR (SELECT COUNT(*) FROM @Menu WHERE UnitPrice > 0) <> 4
    THROW 50100, N'Cần hai rạp demo HN02, HN03 có quầy, nhân viên và đủ bốn sản phẩm mẫu.', 1;

;WITH Calendar AS (
    SELECT @Start AS BusinessDate
    UNION ALL
    SELECT DATEADD(day, 1, BusinessDate) FROM Calendar WHERE BusinessDate < DATEADD(day, -1, @EndExclusive)
), Digits AS (
    SELECT n FROM (VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9)) AS digit (n)
), OrderSlots AS (
    SELECT tens.n * 10 + units.n + 1 AS SlotNo FROM Digits AS tens CROSS JOIN Digits AS units
)
SELECT CONCAT(N'DEMO-HIST-', site.Code, N'-', CONVERT(char(8), cal.BusinessDate, 112), N'-', slot.SlotNo) AS OrderCode,
    site.CinemaId, site.TerminalId, site.EmployeeId, cal.BusinessDate,
    DATEADD(minute, 120 + variation.Seed % 780, CAST(cal.BusinessDate AS datetime2)) AS CreatedAtUtc,
    CASE WHEN slot.SlotNo % 3 = 0 THEN N'QR' ELSE N'Cash' END AS PaymentMethod,
    1 + variation.Seed % 3 AS TicketQuantity,
    CASE WHEN DATEPART(weekday, cal.BusinessDate) >= 6 THEN 90000 ELSE 75000 END AS TicketPrice,
    menu.ProductId, menu.Name AS ProductName, menu.UnitPrice AS ProductPrice,
    CASE WHEN menu.ProductId IS NULL THEN 0 WHEN variation.Seed % 7 = 0 THEN 2 ELSE 1 END AS ProductQuantity
INTO #DraftOrders
FROM Calendar AS cal
JOIN @MonthlyProfile AS profile ON profile.MonthNo = MONTH(cal.BusinessDate)
CROSS JOIN @Sites AS site
JOIN OrderSlots AS slot ON slot.SlotNo <= CASE site.Code WHEN N'HN02' THEN profile.CauGiay ELSE profile.LongBien END
    + CASE WHEN DATEPART(weekday, cal.BusinessDate) >= 6 THEN 9 ELSE 0 END
    + (DAY(cal.BusinessDate) * 5 + site.CinemaId) % 7
CROSS APPLY (VALUES (DATEDIFF(day, @Start, cal.BusinessDate) * 31 + slot.SlotNo * 17 + site.CinemaId * 13)) AS variation (Seed)
LEFT JOIN @Menu AS menu ON menu.Choice = variation.Seed % 7
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.Orders AS existing WHERE existing.CinemaId = site.CinemaId AND existing.BusinessDate = cal.BusinessDate
)
OPTION (MAXRECURSION 366);

INSERT dbo.Orders (OrderCode, IdempotencyKey, CinemaId, TerminalId, EmployeeId, BusinessDate, Status, Channel,
    GrossAmount, DiscountAmount, NetAmount, TicketAmount, ProductAmount, CreatedAtUtc)
OUTPUT inserted.Id, inserted.OrderCode INTO @Added
SELECT d.OrderCode, NEWID(), d.CinemaId, d.TerminalId, d.EmployeeId, d.BusinessDate, N'Paid', N'POS',
    sale.TicketAmount + sale.ProductAmount, 0, sale.TicketAmount + sale.ProductAmount,
    sale.TicketAmount, sale.ProductAmount, d.CreatedAtUtc
FROM #DraftOrders AS d
CROSS APPLY (VALUES (d.TicketQuantity * d.TicketPrice, d.ProductQuantity * COALESCE(d.ProductPrice, 0))) AS sale (TicketAmount, ProductAmount);

INSERT dbo.OrderItems (OrderId, Kind, Description, ProductId, Quantity, UnitPrice, Discount, LineTotal)
SELECT a.Id, N'Ticket', N'Vé (doanh thu lịch sử demo)', NULL, d.TicketQuantity, d.TicketPrice, 0, d.TicketQuantity * d.TicketPrice
FROM @Added AS a JOIN #DraftOrders AS d ON d.OrderCode = a.OrderCode
UNION ALL
SELECT a.Id, N'Product', d.ProductName, d.ProductId, d.ProductQuantity, d.ProductPrice, 0, d.ProductQuantity * d.ProductPrice
FROM @Added AS a JOIN #DraftOrders AS d ON d.OrderCode = a.OrderCode
WHERE d.ProductQuantity > 0;

INSERT dbo.Payments (OrderId, Method, Amount, CashReceived, ChangeAmount, IsSimulated, Status, CreatedAtUtc)
SELECT a.Id, d.PaymentMethod, o.NetAmount, CASE WHEN d.PaymentMethod = N'Cash' THEN o.NetAmount END,
    CASE WHEN d.PaymentMethod = N'Cash' THEN 0 END, 1, N'Success', d.CreatedAtUtc
FROM @Added AS a
JOIN #DraftOrders AS d ON d.OrderCode = a.OrderCode
JOIN dbo.Orders AS o ON o.Id = a.Id;

IF EXISTS (
    SELECT 1 FROM @Added AS a
    JOIN dbo.Orders AS o ON o.Id = a.Id
    WHERE o.NetAmount <> (SELECT COALESCE(SUM(i.LineTotal), 0) FROM dbo.OrderItems AS i WHERE i.OrderId = a.Id)
       OR o.NetAmount <> (SELECT COALESCE(SUM(p.Amount), 0) FROM dbo.Payments AS p WHERE p.OrderId = a.Id)
)
    THROW 50101, N'Doanh thu đơn, chi tiết đơn và thanh toán phải khớp nhau.', 1;

COMMIT TRANSACTION;
SELECT COUNT(*) AS AddedOrders FROM @Added;

SELECT v.BusinessMonth, COUNT(DISTINCT v.BusinessDate) AS DaysWithRevenue, SUM(v.PaidOrderCount) AS PaidOrders,
    SUM(v.TicketRevenue) AS TicketRevenue, SUM(v.FnBRevenue) AS FnBRevenue, SUM(v.NetRevenue) AS NetRevenue
FROM dbo.vw_AI_RevenueDaily AS v JOIN @Sites AS site ON site.CinemaId = v.CinemaId
WHERE v.BusinessDate >= @Start AND v.BusinessDate < @EndExclusive
GROUP BY v.BusinessMonth
ORDER BY v.BusinessMonth;
