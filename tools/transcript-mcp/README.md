# transcript-mcp

MCP server (stdio) cho Claude Code đọc dữ liệu app ghi âm TopTutor: gia sư, học sinh, buổi học,
báo cáo AI và transcript **đã ẩn danh**. Không có tool nào trả audio, và backend cũng không có
route nào cho việc đó (`AgentReadController` chỉ phụ thuộc `IRecorderTranscriptReader`).

Không cần cài gói nào: chỉ dùng thư viện chuẩn của Python 3.10+.

## Tool

| Tool | Gọi | Trả về |
|---|---|---|
| `list_tutors` | `GET /api/agent/recorder/tutors` | Gia sư, số học sinh, số buổi |
| `list_students` | `GET …/students?tutorId=&includeArchived=` | Học sinh: lớp, môn, tên phụ huynh, đồng ý ghi âm, thời khoá biểu (không có SĐT) |
| `list_lessons` | `GET …/lessons?tutorId=&studentId=&from=&to=&status=&onlyWithTranscript=&page=&pageSize=` | Buổi học, mới nhất trước |
| `get_lesson` | `GET …/lessons/{id}` | Chi tiết buổi, báo cáo, tin Zalo, góp ý AI |
| `get_transcript` | `GET …/lessons/{id}/transcript` | JSON transcript đã ẩn danh |

Mốc thời gian là UTC (giờ Việt Nam = UTC+7). Mỗi lượt đọc transcript được backend ghi log
`[AgentTranscriptAccess]`.

## Cài đặt

1. **Tạo khoá** (giữ bí mật, không commit):
   ```bash
   python -c "import secrets; print(secrets.token_urlsafe(32))"
   ```
2. **Đặt khoá trên server backend** bằng biến môi trường `AgentRead__ApiKey`, rồi deploy bản có
   `AgentReadController`. Khoá để trống thì mọi request agent bị từ chối (401).
3. **Đăng ký với Claude Code** (lưu ở cấu hình user, không nằm trong repo):
   ```bash
   claude mcp add toptutor-transcripts --scope user -e TOPTUTOR_AGENT_API_KEY=<khoá> -- python "<đường dẫn tới>/tools/transcript-mcp/server.py"
   ```
   Thêm `-e TOPTUTOR_API_BASE=http://localhost:5000` nếu muốn trỏ tới backend chạy local.
4. Mở Claude Code mới, chạy `/mcp` để kiểm tra server đã kết nối.

Thu hồi quyền: đổi hoặc xoá `AgentRead__ApiKey` trên server.
