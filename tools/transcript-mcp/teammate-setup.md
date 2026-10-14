# TopTutor Agent Access

Connect Claude Code to TopTutor's recorder data: tutors, students, lessons, lesson reports and anonymised transcripts. Read-only, no audio, no code repository needed. Setup takes about five minutes.

## What you need

| | |
|---|---|
| **Claude Code** | The CLI, or the Code tab in the Claude desktop app |
| **Your key** | 64 characters (0–9, a–f), shared with you in the password manager |
| **Check code** | 12 characters, sent separately, to confirm you pasted the key correctly |

## Set up

**1. Load your key into the terminal without showing it.** Run the command, then paste the key **once** (Ctrl+V / Cmd+V) and press Enter. Nothing appears while you paste; that is expected.

Windows (PowerShell):
```powershell
$k = [System.Net.NetworkCredential]::new('', (Read-Host -AsSecureString 'Agent key')).Password
```
macOS / Linux:
```bash
read -s K
```

**2. Check the key.** The 12 characters printed must match the check code you were sent. If they differ, repeat step 1.

Windows:
```powershell
$h = [System.Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($k)); (-join ($h | % { $_.ToString('x2') })).Substring(0,12)
```
macOS / Linux:
```bash
printf %s "$K" | shasum -a 256 | cut -c1-12
```

**3. Register the connection** and clear the key from the terminal.

Windows:
```powershell
claude mcp add --transport http toptutor https://api.toptutor.ai/mcp --scope user --header "X-API-Key: $k"
Remove-Variable k
```
macOS / Linux:
```bash
claude mcp add --transport http toptutor https://api.toptutor.ai/mcp --scope user --header "X-API-Key: $K"
unset K
```

**4. Confirm it is connected.**
```
claude mcp list
```
Expected line: `toptutor: https://api.toptutor.ai/mcp (HTTP) - ✔ Connected`

**5. Start a new Claude Code session and ask.** For example:
- "List the tutors using the recorder app."
- "Which lessons this week already have a transcript?"
- "Read the transcript of lesson `<id>` and summarise where the student struggled."

## What you can read

| Tool | Returns |
|---|---|
| `list_tutors` | Tutors, with student and lesson counts |
| `list_students` | Grade, subject, parent name, recording consent, weekly schedule. No phone numbers |
| `list_lessons` | Lessons, newest first; filter by tutor, student, date, status, has transcript. Times are UTC (Vietnam = UTC+7) |
| `get_lesson` | AI draft, approved report, Zalo message, delivery status, tutor feedback on the AI |
| `get_transcript` | Anonymised transcript: names appear as `[HỌC SINH]`, `[GIA SƯ]`, `[PHỤ HUYNH]` |

## Your key is personal

- This is lesson data about minors. Use it for TopTutor work only.
- Never paste the key into a chat, email, ticket or screenshot. Keep it only in the password manager.
- Every transcript you open is logged under your name.
- If the key may have leaked, tell Khanh. It is revoked and replaced in a minute.

## If something goes wrong

| Problem | Fix |
|---|---|
| Check code does not match | The key was pasted twice or partly. Repeat step 1, paste once with the keyboard shortcut |
| `✘ Failed to connect` | Usually a wrong key. Run `claude mcp remove toptutor --scope user`, then redo steps 1–4 |
| Claude does not see the tools | Open a new session. Sessions started before step 3 do not load the connection |
| "Transcript not ready" | That lesson has no transcript yet, or it passed the 90-day retention and was deleted |

Questions or access requests: Khanh.

