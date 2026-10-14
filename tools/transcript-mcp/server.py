"""MCP server (stdio) cho Claude Code: đọc dữ liệu app ghi âm TopTutor qua /api/agent/recorder/*.

Đọc được gia sư, học sinh, buổi học, báo cáo và transcript đã ẩn danh. Không có tool nào trả
audio — backend cũng không có route nào cho việc đó. Chỉ dùng thư viện chuẩn của Python.

Cấu hình qua biến môi trường:
    TOPTUTOR_AGENT_API_KEY   khoá AgentRead:ApiKey của backend (bắt buộc)
    TOPTUTOR_API_BASE        mặc định https://api.toptutor.ai
"""
import json
import os
import sys
import urllib.error
import urllib.parse
import urllib.request

API_BASE = os.environ.get("TOPTUTOR_API_BASE", "https://api.toptutor.ai").rstrip("/")
API_KEY = os.environ.get("TOPTUTOR_AGENT_API_KEY", "").strip()
PROTOCOL_VERSION = "2025-06-18"
# Cloudflare (Browser Integrity Check) chặn User-Agent mặc định "Python-urllib/x.y" bằng lỗi 1010.
USER_AGENT = "toptutor-transcript-mcp/1.0"

TOOLS = [
    {
        "name": "list_tutors",
        "description": "Danh sách gia sư dùng app ghi âm, kèm số học sinh và số buổi học.",
        "inputSchema": {"type": "object", "properties": {}},
        "path": lambda a: "/tutors",
    },
    {
        "name": "list_students",
        "description": "Danh sách học sinh (lớp, môn, tên phụ huynh, trạng thái đồng ý ghi âm, "
                       "thời khoá biểu). Không có số điện thoại.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "tutor_id": {"type": "string", "description": "Lọc theo gia sư"},
                "include_archived": {"type": "boolean", "description": "Gồm cả học sinh đã lưu trữ"},
            },
        },
        "path": lambda a: "/students" + query(tutorId=a.get("tutor_id"), includeArchived=a.get("include_archived")),
    },
    {
        "name": "list_lessons",
        "description": "Danh sách buổi học, mới nhất trước. Mốc thời gian là UTC (giờ VN = UTC+7). "
                       "status: scheduled, recording, uploading, processing, awaiting_approval, sent, failed, discarded.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "tutor_id": {"type": "string"},
                "student_id": {"type": "string", "description": "UUID học sinh"},
                "from": {"type": "string", "description": "ISO 8601, UTC, so với giờ lên lịch"},
                "to": {"type": "string", "description": "ISO 8601, UTC"},
                "status": {"type": "string"},
                "only_with_transcript": {"type": "boolean"},
                "page": {"type": "integer", "minimum": 1},
                "page_size": {"type": "integer", "minimum": 1, "maximum": 100},
            },
        },
        "path": lambda a: "/lessons" + query(
            tutorId=a.get("tutor_id"), studentId=a.get("student_id"), **{"from": a.get("from")},
            to=a.get("to"), status=a.get("status"), onlyWithTranscript=a.get("only_with_transcript"),
            page=a.get("page"), pageSize=a.get("page_size")),
    },
    {
        "name": "get_lesson",
        "description": "Chi tiết một buổi: lịch, trạng thái, báo cáo AI và bản gia sư đã duyệt, "
                       "tin Zalo, trạng thái gửi, góp ý của gia sư về AI.",
        "inputSchema": {
            "type": "object",
            "properties": {"lesson_id": {"type": "string", "description": "UUID buổi học"}},
            "required": ["lesson_id"],
        },
        "path": lambda a: f"/lessons/{segment(a['lesson_id'])}",
    },
    {
        "name": "get_transcript",
        "description": "Transcript đã ẩn danh của một buổi (JSON, có mốc giờ và người nói). "
                       "Tên học sinh / gia sư / phụ huynh đã thay bằng [HỌC SINH], [GIA SƯ], [PHỤ HUYNH].",
        "inputSchema": {
            "type": "object",
            "properties": {"lesson_id": {"type": "string", "description": "UUID buổi học"}},
            "required": ["lesson_id"],
        },
        "path": lambda a: f"/lessons/{segment(a['lesson_id'])}/transcript",
    },
]


def query(**params):
    clean = {k: (str(v).lower() if isinstance(v, bool) else v) for k, v in params.items() if v not in (None, "")}
    return "?" + urllib.parse.urlencode(clean) if clean else ""


def segment(value):
    return urllib.parse.quote(str(value).strip(), safe="")


def call_api(path):
    if not API_KEY:
        raise RuntimeError("Thiếu biến môi trường TOPTUTOR_AGENT_API_KEY.")
    req = urllib.request.Request(
        f"{API_BASE}/api/agent/recorder{path}",
        headers={"X-API-Key": API_KEY, "Accept": "application/json", "User-Agent": USER_AGENT})
    try:
        with urllib.request.urlopen(req, timeout=60) as res:
            body = json.loads(res.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        detail = e.read().decode("utf-8", "replace")[:500]
        try:
            detail = json.loads(detail).get("message", detail)
        except (ValueError, AttributeError):
            pass
        raise RuntimeError(f"HTTP {e.code}: {detail or e.reason}") from None
    return body.get("content", body)


def handle(msg):
    method, params = msg.get("method"), msg.get("params") or {}
    if method == "initialize":
        return {
            "protocolVersion": params.get("protocolVersion", PROTOCOL_VERSION),
            "capabilities": {"tools": {}},
            "serverInfo": {"name": "toptutor-transcripts", "version": "1.0.0"},
        }
    if method == "ping":
        return {}
    if method == "tools/list":
        return {"tools": [{k: t[k] for k in ("name", "description", "inputSchema")} for t in TOOLS]}
    if method == "tools/call":
        tool = next((t for t in TOOLS if t["name"] == params.get("name")), None)
        if tool is None:
            raise LookupError(f"Không có tool {params.get('name')}")
        try:
            data = call_api(tool["path"](params.get("arguments") or {}))
            return {"content": [{"type": "text", "text": json.dumps(data, ensure_ascii=False, indent=2)}]}
        except (RuntimeError, KeyError, urllib.error.URLError) as e:
            return {"content": [{"type": "text", "text": f"Lỗi: {e}"}], "isError": True}
    raise LookupError(f"Method not found: {method}")


def main():
    stdin = open(sys.stdin.fileno(), encoding="utf-8", closefd=False)
    stdout = open(sys.stdout.fileno(), "w", encoding="utf-8", newline="\n", closefd=False)
    for line in stdin:
        if not line.strip():
            continue
        try:
            msg = json.loads(line)
        except ValueError:
            continue
        if "id" not in msg:
            continue  # notification (vd notifications/initialized): không trả lời
        try:
            reply = {"jsonrpc": "2.0", "id": msg["id"], "result": handle(msg)}
        except LookupError as e:
            reply = {"jsonrpc": "2.0", "id": msg["id"], "error": {"code": -32601, "message": str(e)}}
        except Exception as e:  # noqa: BLE001 — server không được chết vì một request lỗi
            reply = {"jsonrpc": "2.0", "id": msg["id"], "error": {"code": -32603, "message": str(e)}}
        stdout.write(json.dumps(reply, ensure_ascii=False) + "\n")
        stdout.flush()


if __name__ == "__main__":
    main()
