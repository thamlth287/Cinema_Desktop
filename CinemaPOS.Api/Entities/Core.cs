namespace CinemaPOS.Api.Entities;

public class Region {
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<Cinema> Cinemas { get; set; } = new();
}

public class Cinema {
    public int Id { get; set; }
    public int RegionId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public bool IsDemo { get; set; }
    public Region Region { get; set; } = null!;
    public List<Room> Rooms { get; set; } = new();
}

public class Movie {
    public string? TrailerFileName { get; set; }
    public long ReviewVersion { get; set; }
    public string? ReviewSummaryJson { get; set; }
    public int SummarizedReviewCount { get; set; }
    public DateTime? SummaryGeneratedAtUtc { get; set; }
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public int DurationMinutes { get; set; }
    public string Format { get; set; } = "2D";
    public string AgeRating { get; set; } = "P";
    public string Genre { get; set; } = "";
    public string Description { get; set; } = "";
}

public class Room {
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public string Name { get; set; } = "";
    public Cinema Cinema { get; set; } = null!;
    public List<Seat> Seats { get; set; } = new();
}

public class Seat {
    public int Id { get; set; }
    public int RoomId { get; set; }
    public string Row { get; set; } = "";
    public int Number { get; set; }
    public string SeatType { get; set; } = "Standard";
    public int? CoupleGroup { get; set; }
    public bool IsBlocked { get; set; }          // ghế hỏng, không bán
}

public class Showtime {
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public int MovieId { get; set; }
    public int RoomId { get; set; }
    public DateTime StartAt { get; set; }   // lưu giờ UTC
    public DateTime EndAt { get; set; }
    public Movie Movie { get; set; } = null!;
    public Room Room { get; set; } = null!;
}
