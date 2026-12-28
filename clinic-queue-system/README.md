# Clinic Queue

He thong dat lich kham va quan ly hang doi, mon Phat trien ung dung phan tan.

## Kien truc

```text
Patient / Clinic Client
        | REST
        v
Appointment API ---- PostgreSQL
        | outbox
        v
     RabbitMQ ----> Queue Worker ---- PostgreSQL
        ^                                  |
        | queue events                     | outbox
        +---------------------------- Queue Worker
        |
        v
Notification Service ---- SignalR ---- Client
```

Ba service .NET 10 chay doc lap va mot ung dung Console client:

- `ClinicQueue.Api`: tra cuu bac si/khung gio, tao/huy lich hen va xem/cap nhat hang doi.
- `ClinicQueue.Worker`: nhan yeu cau lich hen tu RabbitMQ, cap so thu tu an toan theo bac si/ngay va phat su kien cap nhat.
- `ClinicQueue.Notifications`: phat su kien hang doi den cac client dang ket noi SignalR.
- `ClinicQueue.Client`: ung dung Console de thu cac thao tac API va theo doi SignalR.
- PostgreSQL luu bac si, lich hen, so thu tu va outbox; RabbitMQ luu cac message dang cho.

API va Worker ghi message outbox cung transaction voi thay doi du lieu. Neu RabbitMQ tam thoi khong san sang, dispatcher tiep tuc thu gui lai. Consumer xu ly idempotent theo appointment; ticket number duoc cap bang PostgreSQL upsert atomic. RabbitMQ dung durable queue, persistent message va manual acknowledgement.

## Yeu cau

- Docker Desktop voi Docker Compose.
- Hoac .NET 10 SDK, PostgreSQL 17 va RabbitMQ 4 de chay tung service.

## Chay toan bo bang Docker

1. Copy `.env.example` thanh `.env`; thay password bang gia tri rieng cho may cua ban. Khong commit `.env`.
2. Tu thu muc goc chay:

   ```powershell
   docker compose up --build
   ```

3. API REST: `http://localhost:8080`; SignalR hub: `http://localhost:8081/hubs/queue`; RabbitMQ management: `http://localhost:15672`.
4. Dung he thong: `docker compose down`. Du lieu PostgreSQL/RabbitMQ duoc giu trong named volume. Xoa du lieu chi khi can reset bang `docker compose down -v`.

Chay client Console trong terminal khac (can cai .NET 10 SDK):

```powershell
dotnet run --project src/ClinicQueue.Client
```

Client mac dinh ket noi den API va Notification Service tren `localhost:8080` va `localhost:8081`. Co the doi dia chi bang bien moi truong `CLINIC_API_URL` va `CLINIC_NOTIFICATIONS_URL`.

## API

| Method | Route | Mo ta |
|---|---|---|
| GET | `/doctors` | Danh sach bac si |
| GET | `/doctors/{id}/slots?date=2026-12-30` | Cac khung gio UTC con trong |
| POST | `/appointments` | Dat lich, tao yeu cau xep hang bat dong bo |
| GET | `/appointments/{id}` | Tra cuu lich va so thu tu |
| DELETE | `/appointments/{id}` | Huy lich hen |
| GET | `/queues/{doctorId}?date=2026-12-30` | Xem hang doi theo ngay |
| PATCH | `/queues/{doctorId}/{ticketId}/status` | Chuyen trang thai luot kham |
| GET | `/health` | Health check API |

Tao lich:

```json
{
  "doctorId": 1,
  "patientName": "Nguyen Van A",
  "patientPhone": "0900000000",
  "slotStart": "2026-12-30T09:00:00Z"
}
```

Cap nhat trang thai hang doi:

```json
{ "status": "InService" }
```

Trang thai hop le: `InService` (goi kham) va `Completed` (hoan tat). Khung gio la cac moc 30 phut tu 09:00 den 16:30 UTC. `GET /appointments/{id}` tra ve `Pending` truoc khi worker tao so; sau do tra ve `Confirmed` va `ticketNumber`.

Client SignalR ket noi `/hubs/queue`, goi `JoinDoctorQueue(doctorId)` de tham gia hang doi, lang nghe event `QueueUpdated`, va co the goi `LeaveDoctorQueue(doctorId)` khi roi.

## Vi du PowerShell

```powershell
$date = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
Invoke-RestMethod "http://localhost:8080/doctors"
Invoke-RestMethod "http://localhost:8080/doctors/1/slots?date=$date"

$body = @{
  doctorId = 1
  patientName = "Nguyen Van A"
  patientPhone = "0900000000"
  slotStart = "$date`T09:00:00Z"
} | ConvertTo-Json

$appointment = Invoke-RestMethod -Method Post `
  -Uri "http://localhost:8080/appointments" `
  -ContentType "application/json" -Body $body
Invoke-RestMethod "http://localhost:8080/appointments/$($appointment.id)"
```

## Cau hinh va logging

Gia tri ket noi trong `appsettings.json` chi la gia tri local de chay truc tiep; Docker Compose ghi de bang bien moi truong. Tao `.env` tu `.env.example` de thay port, database va credential. Structured logging mac dinh ghi ra console; xem luong xu ly bang `docker compose logs -f api worker notifications`.

## Cau truc source

```text
src/
  ClinicQueue.Shared/          Entities, EF Core, RabbitMQ, outbox, message contracts
  ClinicQueue.Api/             REST Minimal API
  ClinicQueue.Worker/          RabbitMQ consumer va cap so thu tu
  ClinicQueue.Notifications/   SignalR hub va event consumer
  ClinicQueue.Client/          Console client REST/SignalR
```

Moi service .NET co Dockerfile rieng tai thu muc project. Cac container giao tiep tren `clinic-network` bang service name `postgres`, `rabbitmq`, `api`.

## Day len GitHub

```powershell
git init
git add .
git commit -m "Build distributed clinic queue system"
git branch -M main
git remote add origin https://github.com/<github-user>/<repository>.git
git push -u origin main
```

Tao repository GitHub truoc, thay URL remote bang repository cua ban. Khong dua mat khau `.env` vao Git.
