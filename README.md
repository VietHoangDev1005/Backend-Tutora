# Tutora (Toptutor) – Platform Backend

![CI](https://github.com/<your-github-username>/Tutora-Backend/actions/workflows/ci.yml/badge.svg)

Backend API for **Tutora / Toptutor**, a K-12 online tutoring platform that connects parents and students with verified tutors. It covers the whole lesson lifecycle: finding a tutor, booking and paying, joining a live video lesson, recording it, AI-generated lesson summaries, disputes, and payouts.

> **Team project:** built by a 5-person team at FPT University HCMC (June – November 2026). This is a portfolio copy of the team repository; the full commit history is preserved so each member's work stays attributable. See [My contributions](#my-contributions).

## Tech stack

| Area | Technology |
|---|---|
| API | ASP.NET Core 8 Web API, Swagger (Swashbuckle) |
| Data | PostgreSQL, Entity Framework Core 8 (Npgsql), pgvector |
| Caching & realtime | Redis (StackExchange.Redis), SignalR with Redis backplane |
| Background jobs | Hangfire (PostgreSQL storage) |
| Auth | JWT bearer, Google / Facebook login, BCrypt, OTP for sensitive actions |
| Video & media | Agora RTC + Cloud Recording, FFmpeg, Cloudinary, S3 / Google Cloud Storage |
| AI | Google Gemini (lesson video summaries, homework, knowledge base with vector search) |
| Payments & messaging | payOS, Firebase Cloud Messaging, Zalo OA / ZNS, Resend email |
| Testing | xUnit, EF Core InMemory – **674 unit tests** |
| DevOps | Docker (multi-stage build), docker-compose, GitHub Actions |

## Architecture

Layered (clean-architecture style) solution, `Tutora-platform-backend.sln`:

```
MV.PresentationLayer     → Controllers (~80), SignalR hubs, middleware, startup / DI
        │
MV.ApplicationLayer      → Business services, service interfaces, background jobs (Hangfire)
        │
MV.InfrastructureLayer   → EF Core DbContext, repositories, external clients (Agora, Gemini, payOS, Cloudinary…)
        │
MV.DomainLayer           → Entities, DTOs, enums, error codes, constants
```

`MV.ApplicationLayer.Tests` holds the unit tests for the business layer. SQL migrations live in `migrations/`.

## Main features

- **Tutor onboarding & verification**: profile, subjects/grades, availability, ID (CCCD) verification with OCR / eKYC and manual review
- **Search & booking**: tutor search and sorting, trial lessons, booking packages, payment deadlines, cancellation rules
- **Live lessons**: Agora video rooms, session lobby with realtime presence (SignalR), cloud recording
- **Session lifecycle**: check-in/out, no-show detection, interruptions and continuation sessions, reschedule proposals
- **AI**: Gemini lesson-video summaries, homework generation, knowledge base search
- **Money flow**: escrow, settlement, tutor payouts, parent wallet and withdrawals, commission and revenue reports
- **Disputes & admin**: dispute evidence and resolution, admin dashboard, staff permission groups, Excel export

## Getting started

Requirements: .NET 8 SDK, PostgreSQL, Redis.

```bash
# 1. Configure: copy the example file and fill in your own values
cp .env.example .env
#    (or create MV.PresentationLayer/appsettings.Development.json – it is git-ignored)

# 2. Build and test
dotnet build Tutora-platform-backend.sln
dotnet test MV.ApplicationLayer.Tests

# 3. Run the API (Swagger UI at /swagger)
dotnet run --project MV.PresentationLayer
```

Docker:

```bash
docker build -t tutora-backend .
docker run -p 8080:8080 --env-file .env tutora-backend
```

> No credentials are included in this repository. Third-party features (Agora, Gemini, payOS, Zalo…) need your own keys.

## My contributions

**Nguyễn Viết Hoàng** – Backend Developer (≈260 commits, June – September 2026). Main areas:

- **Class session lifecycle**: interruption policy, continuation and makeup sessions with automatic rescheduling on tutor conflicts, no-show detection and makeup-chain limits, auto-closing abandoned or expired sessions (Hangfire jobs), row-level locking to prevent status-transition races
- **Booking & payment rules**: payment deadlines, blocking past or invalid slots, blocking bookings to suspended tutors, trial-lesson cancellation window
- **Settlement & escrow**: preventing double settlement and double escrow release for interrupted sessions
- **Disputes**: dispute relearning with chain limits, priority classification, attaching the original session recording to dispute responses
- **Live lessons & recording**: Agora Cloud Recording recovery when stopping fails, configurable idle timeout, synced session clocks, lobby presence updates through SignalR
- **AI video summaries**: chain-based Gemini summaries across linked sessions, latency tuning and stage-level timing logs
- **Tutor & user services**: tutor profile, onboarding and verification, user, student and parent services
- **Tests**: unit tests for interruption eligibility, skip-continuation, dispute-relearn limits, recording chains and payment-deadline policy

To browse my commits: `git log --author="Nguyễn Viết Hoàng"`

## Team

Nguyễn Viết Hoàng · Lê Thành Công · Dương Thành Phát · Quan (haiquanng) · Khanh Le
