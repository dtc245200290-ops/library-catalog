using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using ClinicQueue.Shared;
using Microsoft.AspNetCore.SignalR.Client;

var apiUrl = Environment.GetEnvironmentVariable("CLINIC_API_URL") ?? "http://localhost:8080";
var notificationsUrl = Environment.GetEnvironmentVariable("CLINIC_NOTIFICATIONS_URL")
    ?? "http://localhost:8081";
using var http = new HttpClient { BaseAddress = new Uri(apiUrl.TrimEnd('/') + "/") };
var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);

while (true)
{
    Console.WriteLine("""

        === CLINIC QUEUE ===
        1. Xem bac si
        2. Dat lich kham
        3. Tra cuu lich hen
        4. Xem hang doi
        5. Theo doi hang doi truc tiep
        0. Thoat
        """);
    Console.Write("Chon chuc nang: ");
    var choice = Console.ReadLine();
    try
    {
        switch (choice)
        {
            case "1":
                await ListDoctorsAsync(http);
                break;
            case "2":
                await CreateAppointmentAsync(http, jsonOptions);
                break;
            case "3":
                await FindAppointmentAsync(http);
                break;
            case "4":
                await ShowQueueAsync(http);
                break;
            case "5":
                await WatchQueueAsync(notificationsUrl);
                break;
            case "0":
                return;
            default:
                Console.WriteLine("Lua chon khong hop le.");
                break;
        }
    }
    catch (HttpRequestException exception)
    {
        Console.WriteLine($"Khong the ket noi dich vu: {exception.Message}");
    }
    catch (JsonException exception)
    {
        Console.WriteLine($"Khong doc duoc phan hoi API: {exception.Message}");
    }
}

static async Task ListDoctorsAsync(HttpClient http)
{
    var doctors = await http.GetFromJsonAsync<List<DoctorView>>("doctors")
        ?? throw new JsonException("Danh sach bac si rong.");
    foreach (var doctor in doctors)
    {
        Console.WriteLine($"{doctor.Id}. {doctor.Name} - {doctor.Specialty} ({doctor.ClinicName})");
    }
}

static async Task CreateAppointmentAsync(HttpClient http, JsonSerializerOptions jsonOptions)
{
    Console.Write("Ma bac si: ");
    if (!int.TryParse(Console.ReadLine(), out var doctorId))
    {
        Console.WriteLine("Ma bac si khong hop le.");
        return;
    }

    Console.Write("Ho ten benh nhan: ");
    var patientName = Console.ReadLine() ?? "";
    Console.Write("So dien thoai: ");
    var patientPhone = Console.ReadLine() ?? "";
    Console.Write("Thoi gian UTC (vi du 2026-12-30T09:00:00Z): ");
    if (!DateTimeOffset.TryParse(
        Console.ReadLine(),
        CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal,
        out var slotStart))
    {
        Console.WriteLine("Thoi gian khong hop le.");
        return;
    }

    using var response = await http.PostAsJsonAsync("appointments", new
    {
        doctorId,
        patientName,
        patientPhone,
        slotStart = slotStart.ToUniversalTime()
    }, jsonOptions);
    if (!await WriteResponseAsync(response))
    {
        return;
    }

    var appointment = await response.Content.ReadFromJsonAsync<AppointmentView>(jsonOptions);
    Console.WriteLine($"Ma lich hen: {appointment?.Id}; trang thai: {appointment?.Status}");
    Console.WriteLine("Worker se xu ly yeu cau bat dong bo va cap so thu tu.");
}

static async Task FindAppointmentAsync(HttpClient http)
{
    Console.Write("Ma lich hen (GUID): ");
    var id = Console.ReadLine();
    if (!Guid.TryParse(id, out _))
    {
        Console.WriteLine("Ma lich hen khong hop le.");
        return;
    }

    using var response = await http.GetAsync($"appointments/{id}");
    if (await WriteResponseAsync(response))
    {
        Console.WriteLine(await response.Content.ReadAsStringAsync());
    }
}

static async Task ShowQueueAsync(HttpClient http)
{
    Console.Write("Ma bac si: ");
    if (!int.TryParse(Console.ReadLine(), out var doctorId))
    {
        Console.WriteLine("Ma bac si khong hop le.");
        return;
    }

    Console.Write("Ngay UTC (YYYY-MM-DD, Enter = hom nay): ");
    var date = Console.ReadLine();
    var route = string.IsNullOrWhiteSpace(date)
        ? $"queues/{doctorId}"
        : $"queues/{doctorId}?date={Uri.EscapeDataString(date)}";
    using var response = await http.GetAsync(route);
    if (await WriteResponseAsync(response))
    {
        Console.WriteLine(await response.Content.ReadAsStringAsync());
    }
}

static async Task WatchQueueAsync(string notificationsUrl)
{
    Console.Write("Ma bac si can theo doi: ");
    if (!int.TryParse(Console.ReadLine(), out var doctorId))
    {
        Console.WriteLine("Ma bac si khong hop le.");
        return;
    }

    await using var connection = new HubConnectionBuilder()
        .WithUrl(notificationsUrl.TrimEnd('/') + "/hubs/queue")
        .WithAutomaticReconnect()
        .Build();
    using var subscription = connection.On<QueueChanged>("QueueUpdated", update =>
        Console.WriteLine(
            $"Cap nhat hang doi: so {update.TicketNumber}, {update.PatientName}, trang thai {update.Status}"));
    await connection.StartAsync();
    await connection.InvokeAsync("JoinDoctorQueue", doctorId);
    Console.WriteLine("Dang lang nghe; nhan Enter de dung.");
    Console.ReadLine();
    await connection.InvokeAsync("LeaveDoctorQueue", doctorId);
    await connection.StopAsync();
}

static async Task<bool> WriteResponseAsync(HttpResponseMessage response)
{
    if (response.IsSuccessStatusCode)
    {
        return true;
    }

    Console.WriteLine($"API tra ve {(int)response.StatusCode} {response.ReasonPhrase}");
    Console.WriteLine(await response.Content.ReadAsStringAsync());
    return false;
}

public sealed record DoctorView(int Id, string Name, string Specialty, string ClinicName);
public sealed record AppointmentView(Guid Id, string Status);
