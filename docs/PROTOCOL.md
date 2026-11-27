# Giao thức SecureChat (Server của Hải ⇄ Client của Nhân)

**Đường truyền:** TCP, cổng **8888**. Mỗi gói tin = **một dòng JSON** kết thúc bằng `\n` (UTF-8).
Nội dung tin nhắn (Payload của CHAT) luôn là **bản mã** do Client tạo; Server không đọc được.

```json
{ "Type": "...", "Sender": "...", "Receiver": "...", "Payload": "...", "Timestamp": "2026-11-14T10:00:00Z" }
```

## Quy ước phản hồi
- Yêu cầu có phản hồi (`REGISTER`, `LOGIN`, `GET_HISTORY`, `GET_PUBLIC_KEY`): Server trả gói có `Type = "<TYPE>_RESPONSE"`
  (vd `LOGIN` → `LOGIN_RESPONSE`), `Sender = "SERVER"`.
- Thành công: `Payload = "SUCCESS"` (REGISTER, LOGIN) hoặc dữ liệu (GET_HISTORY, GET_PUBLIC_KEY).
  Thất bại: `Payload = "FAIL: lý do"`.
- `CHAT`, `LOGOUT`: không có phản hồi khi thành công. `CHAT` thất bại → Server gửi gói `Type = "ERROR"`, `Payload = lý do`.

## Các loại gói

| Type | Chiều | Dữ liệu |
|---|---|---|
| `REGISTER` | C→S | `Sender` = username. `Payload` = `{"PasswordHash","PublicKey"}`. Username 3-20 ký tự `[A-Za-z0-9_]`, không phân biệt hoa/thường. `PasswordHash` = PBKDF2 do Client tính (`PasswordHasher.Hash`). `PublicKey` = RSA SubjectPublicKeyInfo Base64. → `REGISTER_RESPONSE` |
| `LOGIN` | C→S | `Sender` = username, `Payload` = bản băm mật khẩu. Một tài khoản chỉ online ở một kết nối. → `LOGIN_RESPONSE` |
| `LOGOUT` | C→S | Không cần Payload. Server đánh dấu OFFLINE và báo cho mọi người. Đăng nhập lại trên cùng kết nối cũng tự đăng xuất phiên cũ. |
| `GET_PUBLIC_KEY` | C→S | `Receiver` = tên người cần lấy key. → `GET_PUBLIC_KEY_RESPONSE`, `Payload` = public key Base64 hoặc `FAIL: ...` |
| `CHAT` | C→S | `Receiver` = người nhận, `Payload` = bản mã. Server **ghi đè** `Sender` và `Timestamp`, lưu DB (kể cả khi người nhận offline), rồi chuyển tiếp nếu người nhận đang online. |
| `CHAT` | S→C | Tin nhắn đến: `Sender` = người gửi, `Payload` = bản mã, `Timestamp` = giờ Server. |
| `GET_HISTORY` | C→S | `Receiver` = người đối thoại. → `GET_HISTORY_RESPONSE`, `Payload` = **mảng JSON các gói CHAT** (cũ → mới, tối đa 200) hoặc `FAIL: ...` |
| `STATUS_UPDATE` | S→C | `Sender` = username, `Payload` = `ONLINE` / `OFFLINE`. Gửi khi ai đó đăng nhập, đăng xuất hoặc rớt kết nối. Người vừa đăng nhập nhận danh sách những người đang online. |
| `GET_USERS` | C→S | Không cần Payload. → `GET_USERS_RESPONSE`, `Payload` = mảng JSON `[{"Username","PublicKey","Online"}]` của **mọi** tài khoản (dùng để hiện ai on/off và lấy public key mã hóa phòng chung). |
| `CHAT` tới `#all` | C→S / S→C | **Phòng chung**: `Receiver = "#all"`. `Payload` = bản mã bọc khóa AES cho **tất cả** tài khoản hiện có. Server lưu (Receiver `#all`) và phát cho mọi người đang online (trừ người gửi). `GET_HISTORY` với `Receiver = "#all"` trả 200 tin phòng chung gần nhất. |
| `TYPING` | C→S / S→C | `Receiver` = tên người nhận hoặc `#all`. Server chuyển tiếp `TYPING` (Sender = người đang gõ), không lưu. |
| `FILE_OFFER` | C→S→C | `Receiver` = người nhận file. `Payload` = `{"Id","FileName","Size"}`. Người nhận offline → Server trả lại `FILE_DECLINE` cho người gửi. |
| `FILE_ACCEPT` | C→S→C | Người nhận → người gửi. `Payload` = `{"Id","Port"}`; Server thêm `"Host"` (IP của người nhận). Người gửi mở kết nối TCP **thẳng** tới `Host:Port` và gửi file theo giao thức TcpFileTransfer. |
| `FILE_DECLINE` | C→S→C | `{"Id","Reason"}` - người nhận từ chối (hoặc offline). |
| `FILE_CANCEL` | C→S→C | `{"Id"}` - người gửi rút lại lời đề nghị trước khi được nhận. |
| `ERROR` | S→C | Lỗi chung, vd gửi CHAT khi chưa đăng nhập hoặc gửi cho người không tồn tại. |

## Mã hóa (do Client làm)
Gửi tin cho B: lấy public key của B bằng `GET_PUBLIC_KEY`, rồi
`MessageCipher.Encrypt(text, publicKeyB, publicKeyCuaMinh)` và gửi gói `CHAT`.
Mã hóa cho cả hai để người gửi cũng đọc lại được lịch sử.

## Cơ sở dữ liệu (SQLite, file `securechat.db`)
- `Users(Id, Username UNIQUE NOCASE, PasswordHash, PublicKey, Status)`
- `Messages(Id, Sender, Receiver, EncryptedContent, Timestamp)`

## Gửi file (client → client)
Server chat chỉ chuyển tín hiệu `FILE_*`; **nội dung file không đi qua server**. Người nhận mở một cổng TCP tạm (`FileReceiverServer`, chỉ phục vụ một phiên) sau khi bấm *Nhận*; người gửi kết nối tới cổng đó và dùng đúng giao thức của bài TCP File Transfer
(WELCOME → SEND + tên + kích thước → READY → các chunk 64 KiB → SHA-256 → ACK/NACK). Hỗ trợ tạm dừng / tiếp tục / hủy ở phía người gửi.
Lưu ý: file đi bằng TCP thường (có kiểm tra toàn vẹn SHA-256 nhưng **chưa mã hóa**).
