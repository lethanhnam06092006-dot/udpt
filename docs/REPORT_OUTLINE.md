# Gợi ý bố cục quyển báo cáo — Đề tài 20

> Tài liệu tham khảo giúp sinh viên hoàn thiện quyển báo cáo bài tập lớn nhanh và đầy đủ theo hướng dẫn chung của học phần.

## 1. Giới thiệu & phân tích yêu cầu
- Mô tả bài toán đặt mượn sách phân tán và lý do chọn xử lý bất đồng bộ (giảm độ trễ HTTP, chống quá tải, tránh giữ khóa lâu khi lượng đặt mượn tăng đột biến).
- Yêu cầu chức năng (8 chức năng đề bài) và phi chức năng (chịu lỗi, mở rộng, logging, dockerization).

## 2. Kiến trúc hệ thống

```mermaid
flowchart LR
    U["Trình duyệt người dùng"] --> C["Library.Client\n(Web App + BFF)"]
    C -->|"HTTP + X-Correlation-ID"| A["Library.Api\n(Minimal API)"]
    A -->|"Đọc/Ghi + Outbox"| DB[("PostgreSQL")]
    A -->|"AMQP Publish"| MQ["RabbitMQ\nlibrary.exchange"]
    MQ -->|"reservations.process"| W["Library.Worker"]
    W -->|"TX + FOR UPDATE"| DB
    W -.->|"Lỗi tạm thời"| RQ["reservations.retry\n(TTL 5s)"]
    RQ -.-> MQ
    W -.->|"Hết lượt retry"| DLQ["reservations.dlq"]
```

## 3. Luồng xử lý đặt mượn sách

```mermaid
sequenceDiagram
    participant C as Library.Client
    participant A as Library.Api
    participant DB as PostgreSQL
    participant MQ as RabbitMQ
    participant W as Library.Worker

    C->>A: POST /reservations (X-Correlation-ID)
    A->>DB: BEGIN TX: Insert Reservation(Pending) + OutboxMessage
    DB-->>A: COMMIT
    A->>MQ: Publish ReservationRequestedMessage
    A-->>C: 202 Accepted (status: Pending)
    MQ->>W: Deliver message (manual ACK)
    W->>DB: BEGIN TX: check processed_messages + FOR UPDATE reservation
    W->>DB: UPDATE books SET available_copies = available_copies - 1 WHERE available_copies > 0
    alt Còn bản khả dụng
        W->>DB: UPDATE reservation = Reserved
    else Hết bản khả dụng
        W->>DB: UPDATE reservation = Rejected
    end
    W->>DB: Insert processed_messages + COMMIT
    W->>MQ: BasicAck
```

## 4. Thiết kế cơ sở dữ liệu
- `books` (có CHECK constraint `available_copies >= 0 AND available_copies <= total_copies`)
- `users`
- `reservations` (status: `Pending`, `Reserved`, `Rejected`, `Borrowed`, `Returned`)
- `outbox_messages` (đảm bảo không mất yêu cầu khi RabbitMQ tạm dừng)
- `processed_messages` (đảm bảo idempotent consumer)

## 5. Các cơ chế phân tán mở rộng đã áp dụng
- **Transactional Outbox Pattern** trong `OutboxPublisherService`
- **Retry với TTL Queue & Dead-Letter Queue (DLQ)**
- **Idempotent Consumer**
- **Concurrency Control** (`SELECT ... FOR UPDATE` + conditional `UPDATE`)
- **Correlation ID** xuyên suốt HTTP → RabbitMQ → Worker
- **Health Checks** (`/health`, `/health/live`, `/health/ready`) & **Structured JSON Logging**

## 6. Kết quả thực nghiệm & đánh giá
- Chụp ảnh giao diện Web App (`http://localhost:8080`).
- Chụp ảnh RabbitMQ Management UI (`http://localhost:15672`) hiển thị queue `reservations.process`, `reservations.retry`, `reservations.dlq`.
- Chụp kết quả 3 kịch bản chịu lỗi: (1) dừng Worker, (2) dừng RabbitMQ, (3) đặt mượn đồng thời sách còn 1 bản.
