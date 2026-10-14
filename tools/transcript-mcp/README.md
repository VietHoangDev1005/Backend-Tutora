# Agent đọc dữ liệu app ghi âm (MCP)

Cho Claude Code đọc dữ liệu app ghi âm TopTutor: gia sư, học sinh, buổi học, báo cáo AI và
transcript **đã ẩn danh**. Không có tool nào trả audio, và backend cũng không có route nào cho việc
đó (`AgentReadService` chỉ phụ thuộc `IRecorderTranscriptReader`).

Có hai cách kết nối, cùng 5 tool và cùng dữ liệu:

| Cách | Máy người dùng cần | Dùng khi |
|---|---|---|
| **HTTP: `https://api.toptutor.ai/mcp`** (khuyên dùng) | Chỉ Claude Code và khoá | Mọi máy, không cần repo |
| **stdio: `server.py` trong thư mục này** | Python 3.10+, file `server.py`, khoá | Dự phòng, hoặc trỏ tới backend chạy local |

## Tool

| Tool | Trả về |
|---|---|
| `list_tutors` | Gia sư, số học sinh, số buổi |
| `list_students` | Học sinh: lớp, môn, tên phụ huynh, đồng ý ghi âm, thời khoá biểu (không có SĐT) |
| `list_lessons` | Buổi học, mới nhất trước; lọc theo gia sư, học sinh, ngày, trạng thái, có transcript |
| `get_lesson` | Chi tiết buổi, báo cáo, tin Zalo, góp ý AI |
| `get_transcript` | JSON transcript đã ẩn danh |

Mốc thời gian là UTC (giờ Việt Nam = UTC+7). Mỗi lượt đọc transcript được backend ghi log
`[AgentTranscriptAccess]` kèm tên người dùng của khoá.

## Khoá: mỗi người một khoá

Khoá đặt trong `.env` của backend trên VPS (`/root/tutora-backend/.env`), mỗi người một dòng:

```
AgentRead__Keys__khanh=<khoá của Khanh>
AgentRead__Keys__michael=<khoá của Michael>
```

- Tạo khoá ngay trên VPS (tránh lỗi dán): `openssl rand -hex 32`.
- Sau khi sửa `.env`: `docker compose up -d --force-recreate app`.
- **Thu hồi một người:** xoá dòng của người đó rồi tạo lại container như trên.
- `AgentRead__ApiKey` (khoá đơn đời đầu) vẫn được nhận, với tên `default` trong log.
- Không có khoá nào thì mọi request agent bị 401.

## Kết nối qua HTTP (không cần repo)

```bash
claude mcp add --transport http toptutor https://api.toptutor.ai/mcp --scope user --header "X-API-Key: <khoá>"
```

Kiểm tra: `claude mcp list` phải thấy `toptutor: ✔ Connected`.

Hướng dẫn gửi cho đồng đội (tiếng Anh, kèm bước kiểm tra khoá bằng mã băm): [teammate-setup.md](teammate-setup.md).

## Kết nối qua stdio (`server.py`)

```bash
claude mcp add toptutor-transcripts --scope user -e TOPTUTOR_AGENT_API_KEY=<khoá> -- python "<đường dẫn tới>/tools/transcript-mcp/server.py"
```

Thêm `-e TOPTUTOR_API_BASE=http://localhost:5000` nếu muốn trỏ tới backend chạy local.
