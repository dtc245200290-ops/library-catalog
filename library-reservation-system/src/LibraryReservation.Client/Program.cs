using System.Net.Http.Json;

var baseUrl = Environment.GetEnvironmentVariable("LIBRARY_API_URL") ?? "http://localhost:8080";
using var http = new HttpClient { BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/") };

while (true)
{
    Console.WriteLine("""

        === LIBRARY RESERVATION ===
        1. List books
        2. Create reservation
        3. Check reservation
        4. List user reservations
        0. Exit
        """);
    Console.Write("Select: ");
    try
    {
        switch (Console.ReadLine())
        {
            case "1":
                await ShowBooksAsync(http);
                break;
            case "2":
                await CreateReservationAsync(http);
                break;
            case "3":
                Console.Write("Reservation id (GUID): ");
                await GetAndPrintResponseAsync(http, $"reservations/{Console.ReadLine()}");
                break;
            case "4":
                Console.Write("User id: ");
                await GetAndPrintResponseAsync(http, $"users/{Console.ReadLine()}/reservations");
                break;
            case "0":
                return;
            default:
                Console.WriteLine("Invalid choice.");
                break;
        }
    }
    catch (HttpRequestException exception)
    {
        Console.WriteLine($"API connection failed: {exception.Message}");
    }
}

static async Task ShowBooksAsync(HttpClient http)
{
    var books = await http.GetFromJsonAsync<List<BookView>>("books")
        ?? throw new InvalidOperationException("Book list was empty.");
    foreach (var book in books)
    {
        Console.WriteLine($"{book.Id}. {book.Title} - {book.Author}; available {book.AvailableCopies}/{book.TotalCopies}");
    }
}

static async Task CreateReservationAsync(HttpClient http)
{
    Console.Write("Book id: ");
    if (!int.TryParse(Console.ReadLine(), out var bookId))
    {
        Console.WriteLine("Invalid book id.");
        return;
    }

    Console.Write("User id (seed users: 1 or 2): ");
    if (!int.TryParse(Console.ReadLine(), out var userId))
    {
        Console.WriteLine("Invalid user id.");
        return;
    }

    using var response = await http.PostAsJsonAsync("reservations", new { bookId, userId });
    await PrintResponseAsync(response);
}

static async Task GetAndPrintResponseAsync(HttpClient http, string path)
{
    using var response = await http.GetAsync(path);
    await PrintResponseAsync(response);
}

static async Task PrintResponseAsync(HttpResponseMessage response)
{
    Console.WriteLine($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
    Console.WriteLine(await response.Content.ReadAsStringAsync());
}

public sealed record BookView(
    int Id, string Title, string Author, string Isbn, int TotalCopies, int AvailableCopies);
