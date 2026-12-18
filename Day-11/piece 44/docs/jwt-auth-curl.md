# JWT auth: setup and curl evidence (Day-02/piece 12)

## Run it locally

The API will not start without a signing key (it checks at startup). The key is a secret, so it
is never in appsettings.json. Set it once with user-secrets, from the `QuotesApi` folder:

```powershell
$keyBytes = New-Object byte[] 32
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($keyBytes)
dotnet user-secrets set "Jwt:SigningKey" ([Convert]::ToBase64String($keyBytes))
```

(Works in Windows PowerShell 5.1 and PowerShell 7. The shorter
`[RandomNumberGenerator]::GetBytes(32)` exists only in PowerShell 7 / .NET Core, and in 5.1 it
fails with "does not contain a method named 'GetBytes'".)

There is no sign-up endpoint yet. In Development the API creates one user from these settings:

```powershell
dotnet user-secrets set "DevUser:Email" "demo@example.com"
dotnet user-secrets set "DevUser:Password" "<pick a password>"
```

Outside Development, set `Jwt__SigningKey` as an environment variable (or a secret store).

## The three curls (real run, 2026-12-08)

Captured against `dotnet run --launch-profile http` with a temporary database and a random
signing key used only for this run (so the tokens below are useless now). The expired token was
signed with that same key, issuer and audience, but with `exp` an hour in the past.

```text
### 1. No token
$ curl -i -X POST http://localhost:5282/api/quotes -H "Content-Type: application/json" -d '{"author":"Seneca","text":"Luck is what happens when preparation meets opportunity."}'
HTTP/1.1 401 Unauthorized
Content-Length: 0
Date: Tue, 08 Dec 2026 12:36:48 GMT
Server: Kestrel
WWW-Authenticate: Bearer



### Login
$ curl -i -X POST http://localhost:5282/api/auth/login -H "Content-Type: application/json" -d '{"email":"demo@example.com","password":"Demo-Passw0rd!"}'
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8
Date: Tue, 08 Dec 2026 12:36:48 GMT
Server: Kestrel
Transfer-Encoding: chunked

{"access_token":"eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJhdWQiOiJRdW90ZXNBcGkiLCJpc3MiOiJRdW90ZXNBcGkiLCJleHAiOjE3OTY3MzQzMDksImlhdCI6MTc5NjczMzQwOSwibmJmIjoxNzk2NzMzNDA5LCJzdWIiOiIxIiwiZW1haWwiOiJkZW1vQGV4YW1wbGUuY29tIiwianRpIjoiZGFmOTY3ZDItZDQ5NC00YmE4LWE1ODktNzgwMmQzZDgxZDM0In0.-hS3toQy6AXJeVvwpzil3BplQTN2AqdhzlIki7iFNH8","refresh_token":"LQ6L43rF1U1uhsJ43JLKyKIroGhFGdDTDd3M8X36pJY","expires_in":900}


### 2. Valid token
$ curl -i -X POST http://localhost:5282/api/quotes -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" -d '{"author":"Seneca","text":"Luck is what happens when preparation meets opportunity."}'
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Date: Tue, 08 Dec 2026 12:36:50 GMT
Server: Kestrel
Location: /api/quotes/1
Transfer-Encoding: chunked

{"id":1,"author":"Seneca","text":"Luck is what happens when preparation meets opportunity."}

### 3. Expired token
$ curl -i -X POST http://localhost:5282/api/quotes -H "Authorization: Bearer $EXPIRED" -H "Content-Type: application/json" -d '{"author":"Seneca","text":"Luck is what happens when preparation meets opportunity."}'
HTTP/1.1 401 Unauthorized
Content-Length: 0
Date: Tue, 08 Dec 2026 12:36:50 GMT
Server: Kestrel
WWW-Authenticate: Bearer error="invalid_token", error_description="The token expired at '12/08/2026 11:51:43'"



### GET stays open
HTTP/1.1 200 OK
```
