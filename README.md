# Đề tài 20 — Hệ thống thư viện và đặt mượn sách phân tán

Ứng dụng phân tán xây dựng bằng **C# / .NET 10**, **ASP.NET Core Minimal API**, **RabbitMQ**, **PostgreSQL**, và **Docker Compose**, đáp ứng đầy đủ yêu cầu bắt buộc và các yêu cầu mở rộng (Transactional Outbox, Retry & Dead-Letter Queue, Idempotent Consumer, Correlation ID, Health Check, Structured JSON Logging).

## 1. Kiến trúc hệ thống

```text
Browser ──► Library.Client (Web App, :8080)
                  │  HTTP (library-net: http://library-api:8080)
                  ▼
            Library.Api (Minimal API, :5000) ──► PostgreSQL (:5432)
                  │                                    ▲
                  │ Transactional Outbox               │
                  │ + AMQP (durable/persistent)        │ Atomic TX
                  ▼                                    │ + FOR UPDATE
            RabbitMQ (library.exchange)                │
             ├── reservations.process ──► Library.Worker
             ├── reservations.retry (TTL 5s, max 3)
             └── reservations.dlq (Dead-Letter Queue)
```

### Các service trong `docker-compose.yml`
| Service | Vai trò | Port (host → container) |
|---|---|---|
| `library-client` | Web App (ASP.NET Core serving UI + BFF proxy tới `library-api`) | `8080 → 8080` |
| `library-api` | Minimal API, OpenAPI, Health Check, Outbox Publisher | `5000 → 8080` |
| `library-worker` | Background Worker tiêu thụ RabbitMQ, kiểm tra & giữ sách | nội bộ |
| `rabbitmq` | Message Broker + Management UI | `5672`, `15672` |
| `postgres` | Cơ sở dữ liệu PostgreSQL 17 (volume `pg_data`) | `5432 → 5432` |

## 2. Cấu trúc thư mục

```text
.
├── Directory.Build.props       # Cấu hình chung net10.0
├── docker-compose.yml          # Khởi chạy toàn bộ hệ thống
├── .env.example                # Mẫu biến môi trường (tách khỏi mã nguồn)
├── requests.http               # Bộ kịch bản kiểm thử REST API
├── docs/REPORT_OUTLINE.md      # Gợi ý bố cục quyển báo cáo & sơ đồ Mermaid
└── src/
    ├── Library.Shared/         # Entities, DTOs, DbContext, Seed, RabbitMQ topology
    ├── Library.Api/            # Minimal API + OutboxPublisherService + Health checks
    ├── Library.Worker/         # Consumer + ReservationProcessor (atomic + idempotent)
    └── Library.Client/         # Web App UI + BFF proxy gọi Library.Api
```

## 3. Vòng đời trạng thái đặt mượn

```text
Pending ──(còn sách)──► Reserved ──(/borrow)──► Borrowed ──(/return)──► Returned
   │
   └──(hết sách)──► Rejected
```

1. Client gọi `POST /reservations`.
2. `Library.Api` ghi bản ghi `Reservation (Pending)` + `OutboxMessage` trong **một transaction** PostgreSQL, publish sang RabbitMQ (`reservations.process`) và trả **`202 Accepted`**.
3. `Library.Worker` đọc message, kiểm tra idempotency (`processed_messages`), khóa dòng (`FOR UPDATE`) và trừ `available_copies` nguyên tử (`WHERE available_copies > 0`).
4. Cập nhật trạng thái sang **`Reserved`** (hoặc **`Rejected`** nếu hết bản khả dụng).
5. Thủ thư/người dùng xác nhận nhận sách (`Borrowed`) và trả sách (`Returned`, tự động cộng lại `available_copies`).

## 4. API

### Các API tối thiểu (theo đề bài)
| Method | Endpoint | Mô tả |
|---|---|---|
| `GET` | `/books` | Danh sách sách (hỗ trợ `?search=`, `?category=`, `?availableOnly=true`) |
| `GET` | `/books/{id}` | Chi tiết sách & số bản khả dụng |
| `POST` | `/reservations` | Tạo yêu cầu đặt mượn bất đồng bộ (`202 Accepted`) |
| `GET` | `/reservations/{id}` | Tra cứu trạng thái một yêu cầu đặt mượn |
| `GET` | `/users/{userId}/reservations` | Danh sách sách đã đặt/đang mượn của người dùng (`?status=`) |

### API bổ trợ
| Method | Endpoint | Mô tả |
|---|---|---|
| `POST` | `/books` | Thêm đầu sách mới |
| `GET` | `/users` | Danh sách người dùng mẫu |
| `GET` | `/reservations` | Giám sát toàn bộ yêu cầu (`?status=&userId=&bookId=`) |
| `POST` | `/reservations/{id}/borrow` | Chuyển `Reserved → Borrowed` |
| `POST` | `/reservations/{id}/return` | Chuyển `Borrowed → Returned` (+1 `available_copies`) |
| `GET` | `/stats` | Thống kê tổng quan & số message chờ trong Outbox |
| `GET` | `/health`, `/health/live`, `/health/ready` | Health check PostgreSQL & RabbitMQ |
| `GET` | `/openapi/v1.json` | Tài liệu OpenAPI 3 |

## 5. Khởi chạy hệ thống bằng Docker Compose

### Bước 1: Tạo file `.env` (tùy chọn)
```powershell
Copy-Item .env.example .env
```
*(Nếu không tạo `.env`, `docker-compose.yml` có giá trị mặc định an toàn cho môi trường phát triển cục bộ.)*

### Bước 2: Build và chạy toàn bộ hệ thống
```powershell
docker compose up --build -d
```

### Bước 3: Truy cập các dịch vụ
- **Web App Client:** http://localhost:8080
- **Library API:** http://localhost:5000 (`GET /books`, `GET /health`, `GET /openapi/v1.json`)
- **RabbitMQ Management UI:** http://localhost:15672 (mặc định `library_mq` / `library_mq_pass_dev` hoặc theo `.env`)

### Dừng hệ thống
```powershell
docker compose down          # giữ dữ liệu DB/MQ
docker compose down -v       # xóa cả volume dữ liệu
```

## 6. Dữ liệu mẫu tự động (Seed Data)

Hệ thống tự động khởi tạo schema và 8 đầu sách, 4 sinh viên khi khởi động lần đầu:
- **Người dùng mẫu:** `SV2025001`..`SV2025004` (`11111111-1111-1111-1111-111111111101` .. `104`).
- **Sách nhiều bản:** *Designing Data-Intensive Applications* (`3` bản), *Clean Code* (`5` bản).
- **Sách chỉ còn 1 bản (demo tranh chấp đồng thời):** *Distributed Systems: Principles and Paradigms* (`1` bản), *Database Internals* (`1` bản).
- **Sách đã hết bản (demo `Rejected`):** *Domain-Driven Design* (`0/1` bản).

## 7. Kịch bản demo chịu lỗi & phục hồi (khi bảo vệ)

### Kịch bản A: `Library.Worker` tạm dừng
1. Tắt worker: `docker compose stop library-worker`
2. Trên Web App (`http://localhost:8080`), gửi yêu cầu đặt mượn → trạng thái dừng ở **`Pending`**.
3. Mở RabbitMQ UI (`http://localhost:15672`) → thấy message đang nằm bền vững trong queue `reservations.process`.
4. Khởi động lại worker: `docker compose start library-worker` → worker tự tiêu thụ và chuyển trạng thái sang **`Reserved`** / **`Rejected`**.

### Kịch bản B: `RabbitMQ` tạm dừng (Transactional Outbox)
1. Tắt broker: `docker compose stop rabbitmq`
2. Health pill trên Web App chuyển sang `DB OK • MQ gián đoạn`.
3. Vẫn gửi yêu cầu đặt mượn → `Library.Api` vẫn nhận `202 Accepted`, lưu `Pending` + `outbox_messages` (banner Outbox hiện lên).
4. Khởi động lại broker: `docker compose start rabbitmq` → `OutboxPublisherService` tự đẩy message sang RabbitMQ, `Library.Worker` xử lý bình thường mà **không mất yêu cầu**.

### Kịch bản C: Đặt mượn đồng thời bản sách cuối cùng
Gửi song song 2 request `POST /reservations` cho sách chỉ còn `1` bản (`22222222-2222-2222-2222-222222222202`) với 2 user khác nhau → đúng **1** yêu cầu `Reserved`, **1** yêu cầu `Rejected`, `available_copies` luôn `= 0` (không bao giờ âm).

### Kịch bản D: Theo dõi log theo Correlation ID
```powershell
docker compose logs library-api library-worker
```
Mỗi bản ghi JSON log chứa trường `CorrelationId` xuyên suốt từ Client → API → RabbitMQ → Worker.
