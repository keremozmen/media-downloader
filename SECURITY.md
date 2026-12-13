# Security / Güvenlik

- Never include session cookie files, credentials, personal download logs or local application data in issues or pull requests.
- The optional session file is encrypted with Windows DPAPI for the current user. A plaintext working copy exists during processing; an abnormal shutdown may leave it behind. The original imported file is not deleted by the application.
- Removing the saved local session does not revoke the upstream account session. If credentials were shared, revoke them through the account provider.
- Release executables are unsigned. SHA256.txt verifies file integrity against the published release checksum, not publisher identity.
- Report a security issue privately via GitHub private vulnerability reporting if enabled; otherwise do not disclose credentials or exploit details publicly.

## Türkçe
Hata bildirirken kişisel yolları ve hesap bilgilerini temizle. Oturum dosyasının kendisini hiçbir zaman paylaşma. Uygulama yalnızca indirme hakkı olan içeriklerde kullanılmalıdır.
