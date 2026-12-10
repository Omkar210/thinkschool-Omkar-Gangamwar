# Refresh token rotation: curl evidence (Day-02/piece 13)

Setup is the same as piece 12 (see `jwt-auth-curl.md`): set `Jwt:SigningKey` and, for local login,
`DevUser:Email` / `DevUser:Password` with user-secrets.

## Real run, 2026-12-08

The database was first created by **piece 12** and given one piece 12 refresh token
(`legacy-token-from-piece-12`). Piece 13 then started on it, applied the
`AddRefreshTokenRotation` migration (which revokes pre-rotation tokens), and these requests ran.
The signing key was random and used only for this run, so the tokens below are useless now.

```text
### 0. Old piece 12 token after the upgrade
$ curl -i -X POST http://localhost:5282/api/auth/refresh -H "Content-Type: application/json" -d '{"refresh_token":"legacy-token-from-piece-12"}'
HTTP/1.1 401 Unauthorized
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.2","title":"Invalid refresh token.","status":401,"detail":"Log in again to get a new token pair."}

### 1. Login -> R1
HTTP/1.1 200 OK
{"access_token":"eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJhdWQiOiJRdW90ZXNBcGkiLCJpc3MiOiJRdW90ZXNBcGkiLCJleHAiOjE3OTY3MzU5NTAsImlhdCI6MTc5NjczNTA1MCwibmJmIjoxNzk2NzM1MDUwLCJzdWIiOiIyIiwiZW1haWwiOiJkZW1vQGV4YW1wbGUuY29tIiwianRpIjoiMzNjM2ViYTAtNGUzMC00MjQyLWFmYTItNTY0YTE1MzY5M2UxIn0.zSCX-t3GCJ5IsJlDm1WhbsU0y6saYSdIa3Q3o8nedBs","refresh_token":"2JcD8VkNhc08lpJpU6t0imeqLmeJRzCiKuJoDcGXsD8","expires_in":900}

### 2. Refresh R1 -> R2 (rotation)
$ curl -i -X POST http://localhost:5282/api/auth/refresh -H "Content-Type: application/json" -d '{"refresh_token":"'$R1'"}'
HTTP/1.1 200 OK
{"access_token":"eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJhdWQiOiJRdW90ZXNBcGkiLCJpc3MiOiJRdW90ZXNBcGkiLCJleHAiOjE3OTY3MzU5NTMsImlhdCI6MTc5NjczNTA1MywibmJmIjoxNzk2NzM1MDUzLCJzdWIiOiIyIiwiZW1haWwiOiJkZW1vQGV4YW1wbGUuY29tIiwianRpIjoiMTA0MTFiYTQtMjFlOS00YzNlLWE5NGQtNjQ5MzkyNTlkNDYwIn0.Y_vJnwOh_wagsk079qGnuu7igaOik1CoruR8s1O_S14","refresh_token":"-3E_yelLnDnKZ3AJ6T9ZYCzetjRPoA5oTG7HYafmyWo","expires_in":900}

### 3. Refresh R1 AGAIN (reuse of a replaced token)
HTTP/1.1 401 Unauthorized
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.2","title":"Invalid refresh token.","status":401,"detail":"Log in again to get a new token pair."}

### 4. Refresh R2 (the live token) -> dead too, chain revoked
HTTP/1.1 401 Unauthorized
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.2","title":"Invalid refresh token.","status":401,"detail":"Log in again to get a new token pair."}

### 5. Logout
$ curl -i -X POST http://localhost:5282/api/auth/logout -H "Content-Type: application/json" -d '{"refresh_token":"'$R'"}'
HTTP/1.1 204 No Content
then refresh it:
HTTP/1.1 401 Unauthorized
```

Server log for step 3, the security event:

```text
warn: QuotesApi.Auth.AuthService[4001]
      SECURITY: replaced refresh token 2 was presented again for user 2. Revoked 1 active token(s) in family 7698b91e-5850-4e1e-9733-0fc8dd9f3abc; the user must log in again.
```
