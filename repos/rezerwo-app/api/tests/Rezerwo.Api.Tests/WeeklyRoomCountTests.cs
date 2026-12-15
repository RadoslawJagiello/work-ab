using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

// Finance week: Monday 06:00 to the next Monday 06:00 in the office's local time.
// Week of 2026-11-23: Warsaw (UTC+1) 2026-11-23T05:00Z..2026-11-30T05:00Z,
// Lisbon (UTC+0) 2026-11-23T06:00Z..2026-11-30T06:00Z.
[TestFixture]
public sealed class WeeklyRoomCountTests
{
    // Seeded rooms: Warsaw 1 Wisła, 2 Odra, 3 Warta, 4 Narew, 5 Pilica (6 Bzura inactive);
    // Lisbon 7 Tejo, 8 Douro, 9 Sado.
    [Test]
    public async Task Rooms_return_confirmed_bookings_starting_in_the_office_finance_week()
    {
        using var app = await CreateAppAsync("2026-11-25T12:00:00Z");
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, "/rooms");

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 2,
                    [2] = 1,
                    [3] = 0,
                    [4] = 1,
                    [5] = 0,
                    [7] = 1,
                    [8] = 0,
                    [9] = 1,
                }
            )
        );
    }

    [Test]
    public async Task Monday_before_six_still_belongs_to_the_previous_week()
    {
        // 2026-11-30 05:30 in Warsaw, 04:30 in Lisbon.
        using var app = await CreateAppAsync("2026-11-30T04:30:00Z");
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, "/rooms");

        Assert.That(counts[1], Is.EqualTo(2));
        Assert.That(counts[3], Is.EqualTo(0));
        Assert.That(counts[7], Is.EqualTo(1));
        Assert.That(counts[9], Is.EqualTo(1));
    }

    [Test]
    public async Task Same_clock_gives_separate_weeks_for_warsaw_and_lisbon()
    {
        // 06:00 in Warsaw (new week), 05:00 in Lisbon (still the previous week).
        using var app = await CreateAppAsync("2026-11-30T05:00:00Z");
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, "/rooms");

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 1,
                    [2] = 0,
                    [3] = 1,
                    [4] = 0,
                    [5] = 0,
                    [7] = 1,
                    [8] = 0,
                    [9] = 1,
                }
            )
        );
    }

    [Test]
    public async Task Office_filter_keeps_weekly_counts()
    {
        using var app = await CreateAppAsync("2026-11-25T12:00:00Z");
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, "/rooms?officeId=2");

        Assert.That(
            counts,
            Is.EqualTo(new Dictionary<int, int> { [7] = 1, [8] = 0, [9] = 1 })
        );
    }

    [TestCase("TABLICA")]
    [TestCase("tablica")]
    public async Task Equipment_filter_is_case_insensitive_and_keeps_weekly_counts(
        string equipment
    )
    {
        using var app = await CreateAppAsync("2026-11-25T12:00:00Z");
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, $"/rooms?equipment={equipment}");

        Assert.That(
            counts,
            Is.EqualTo(new Dictionary<int, int> { [1] = 2, [2] = 1, [3] = 0, [8] = 0 })
        );
    }

    [Test]
    public async Task Office_and_equipment_filters_combine()
    {
        using var app = await CreateAppAsync("2026-11-25T12:00:00Z");
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, "/rooms?officeId=2&equipment=Wideokonferencja");

        Assert.That(counts, Is.EqualTo(new Dictionary<int, int> { [7] = 1, [9] = 1 }));
    }

    [Test]
    public async Task Only_room_list_returns_weekly_booking_count()
    {
        using var app = await CreateAppAsync("2026-11-25T12:00:00Z");
        using var client = CreateClient(app);

        foreach (var path in new[] { "/offices", "/rooms/1/availability?date=2026-11-23" })
        {
            using var response = await client.GetAsync(path);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), path);
            var body = await response.Content.ReadAsStringAsync();
            Assert.That(body, Does.Not.Contain("weekly_booking_count"), path);
        }
    }

    private static async Task<ApiFactory> CreateAppAsync(string now)
    {
        var app = new ApiFactory();
        // Starting the host migrates and seeds the database at the factory's default time.
        app.CreateClient().Dispose();
        app.Clock.AdjustTime(DateTimeOffset.Parse(now));

        await using var c = app.Services.GetRequiredService<Db>().Open();
        await c.ExecuteAsync("DELETE FROM bookings");
        // Week boundaries fall at 06:00 local time, outside office hours, so they cannot
        // be booked through the API.
        foreach (
            var (room, start, status) in new[]
            {
                // Warsaw
                (1, "2026-11-23T05:00:00Z", "confirmed"), // start of week: counted
                (1, "2026-11-26T09:00:00Z", "confirmed"),
                (1, "2026-11-30T05:00:00Z", "confirmed"), // end of week: not counted
                (2, "2026-11-23T04:00:00Z", "confirmed"), // overlaps the week start: not counted
                (2, "2026-11-24T10:00:00Z", "cancelled"),
                (2, "2026-11-25T10:00:00Z", "confirmed"),
                (3, "2026-11-30T05:30:00Z", "confirmed"), // in Lisbon's week, not Warsaw's
                (4, "2026-11-23T05:30:00Z", "confirmed"), // in Warsaw's week, not Lisbon's
                (6, "2026-11-25T10:00:00Z", "confirmed"), // inactive room
                // Lisbon
                (7, "2026-11-23T06:00:00Z", "confirmed"), // start of week: counted
                (7, "2026-11-30T06:00:00Z", "confirmed"), // end of week: not counted
                (8, "2026-11-23T05:30:00Z", "confirmed"), // in Warsaw's week, not Lisbon's
                (9, "2026-11-30T05:30:00Z", "confirmed"), // in Lisbon's week, not Warsaw's
            }
        )
        {
            var startsAt = DateTimeOffset.Parse(start).UtcDateTime;
            await c.ExecuteAsync(
                "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                    + "starts_at_utc,ends_at_utc,status,cost_minor,created_at_utc,cancelled_at_utc) "
                    + "VALUES(@room,1,1,'Granica tygodnia',1,@start,@end,@status,0,@created,@cancelled)",
                new
                {
                    room,
                    start = startsAt,
                    end = startsAt.AddHours(2),
                    status,
                    created = startsAt.AddDays(-2),
                    cancelled = status == "cancelled" ? startsAt.AddDays(-1) : (DateTime?)null,
                }
            );
        }
        return app;
    }

    private static HttpClient CreateClient(ApiFactory app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        return client;
    }

    private static async Task<Dictionary<int, int>> GetCountsAsync(HttpClient client, string path)
    {
        var rooms = await client.GetFromJsonAsync<JsonElement[]>(path);
        return rooms!.ToDictionary(
            room => room.GetProperty("id").GetInt32(),
            room => room.GetProperty("weekly_booking_count").GetInt32()
        );
    }
}
