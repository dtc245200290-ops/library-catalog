# Distributed Library Reservation

De tai 20 - He thong thu vien va dat muon sach phan tan.

## Architecture

```text
Console Client -> Library Minimal API -> PostgreSQL
                         |
                       Outbox
                         v
                      RabbitMQ -> Reservation Worker -> PostgreSQL
```

- `LibraryReservation.Api`: book lookup, availability, reservation requests and status tracking.
- `LibraryReservation.Worker`: consumes reservation requests asynchronously and atomically reserves an available copy.
- `LibraryReservation.Shared`: EF Core entities, PostgreSQL context, RabbitMQ contract and transactional outbox.
- `LibraryReservation.Client`: console client for demonstrating the main flows.
- PostgreSQL stores books, copy counts, users, reservations and outbox messages.
- RabbitMQ uses durable queues, persistent messages and manual acknowledgements. The API's transactional outbox retries publication when RabbitMQ is temporarily unavailable; the worker retries its connection and processes duplicate deliveries idempotently.

## Run with Docker Compose

1. Copy `.env.example` to `.env` and replace the sample passwords.
2. From this directory run:

   ```powershell
   docker compose up --build
   ```

3. API: `http://localhost:8080`; RabbitMQ management: `http://localhost:15672`.
4. Stop with `docker compose down`. Named volumes preserve the database and broker data. `docker compose down -v` removes that data.
5. In another terminal, with .NET 10 SDK installed, run the console client:

   ```powershell
   dotnet run --project src/LibraryReservation.Client
   ```

## API

| Method | Route | Description |
|---|---|---|
| GET | `/books` | List books and copy availability |
| GET | `/books?availableOnly=true` | List books with available copies |
| GET | `/books/{id}` | Book detail |
| POST | `/reservations` | Submit an asynchronous borrow request |
| GET | `/reservations/{id}` | Check reservation status |
| GET | `/users/{userId}/reservations` | List a user's reservations |
| PATCH | `/reservations/{id}/status` | Move Reserved -> Borrowed -> Returned |
| GET | `/health` | API health check |

Example request:

```json
{ "bookId": 1, "userId": 1 }
```

The initial response has status `Pending`. The worker changes it to `Reserved` when a copy is available or `Rejected` otherwise. Reservation is idempotent under duplicate RabbitMQ delivery, and the available-copy decrement is atomic in PostgreSQL.

To mark a reserved copy as borrowed, then returned:

```http
PATCH /reservations/{id}/status
Content-Type: application/json

{ "status": "Borrowed" }
```

Send the same request with `"Returned"` after the book is returned. Only the transitions `Reserved -> Borrowed -> Returned` are accepted; returning a book restores its available-copy count.

Two demonstration users (IDs 1 and 2) and three sample books are seeded at database creation.
