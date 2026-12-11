# Collection aggregate - curl evidence

Captured 2026-12-08T06:54:56Z against `dotnet run` on a fresh SQLite database, after seeding quotes with POST /api/quotes. traceIds are per-request.

## Main run (all invariants)

```text
### 1. Create a collection
$ curl -X POST http://localhost:5282/api/collections -H 'Content-Type: application/json' -d '{"name":"Favourite Stoics","ownerId":"omkar"}'
{"id":1,"name":"Favourite Stoics","ownerId":"omkar","items":[]}
HTTP 201

### 2. Add quote 1
$ curl -X POST http://localhost:5282/api/collections/1/items -H 'Content-Type: application/json' -d '{"quoteId":1}'
{"id":1,"name":"Favourite Stoics","ownerId":"omkar","items":[{"quoteId":1,"addedAt":"2026-12-08T06:53:35.7048761Z"}]}
HTTP 200

### 3. INVARIANT: add the same quote twice -> 400
$ curl -X POST http://localhost:5282/api/collections/1/items -H 'Content-Type: application/json' -d '{"quoteId":1}'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"instance":"/api/collections/1/items","errors":{"quoteId":["Quote 1 is already in this collection."]},"traceId":"0HNQKUVS8S0JB:00000001"}
HTTP 400

### 4. INVARIANT: name too short -> 400
$ curl -X POST http://localhost:5282/api/collections -H 'Content-Type: application/json' -d '{"name":"ab","ownerId":"omkar"}'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"instance":"/api/collections","errors":{"name":["Name must be between 3 and 80 characters."]},"traceId":"0HNQKUVS8S0JC:00000001"}
HTTP 400

### 5. INVARIANT: blank name -> 400
$ curl -X POST http://localhost:5282/api/collections -H 'Content-Type: application/json' -d '{"name":"   ","ownerId":"omkar"}'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"instance":"/api/collections","errors":{"name":["Name is required."]},"traceId":"0HNQKUVS8S0JD:00000001"}
HTTP 400

### 6. INVARIANT: name 81 chars -> 400
$ curl -X POST http://localhost:5282/api/collections -H 'Content-Type: application/json' -d '{"name":"xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx","ownerId":"omkar"}'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"instance":"/api/collections","errors":{"name":["Name must be between 3 and 80 characters."]},"traceId":"0HNQKUVS8S0JE:00000001"}
HTTP 400

### 7. Missing ownerId -> 400
$ curl -X POST http://localhost:5282/api/collections -H 'Content-Type: application/json' -d '{"name":"No owner"}'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"instance":"/api/collections","errors":{"ownerId":["OwnerId is required."]},"traceId":"0HNQKUVS8S0JF:00000001"}
HTTP 400

### 8. quoteId 0 -> 400
$ curl -X POST http://localhost:5282/api/collections/1/items -H 'Content-Type: application/json' -d '{"quoteId":0}'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"instance":"/api/collections/1/items","errors":{"quoteId":["QuoteId must be a positive number."]},"traceId":"0HNQKUVS8S0JG:00000001"}
HTTP 400

### 9. Quote that does not exist -> 404
$ curl -X POST http://localhost:5282/api/collections/1/items -H 'Content-Type: application/json' -d '{"quoteId":999}'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.5","title":"Quote not found","status":404,"detail":"Quote 999 does not exist."}
HTTP 404

### 10. Collection that does not exist -> 404
$ curl -X POST http://localhost:5282/api/collections/999/items -H 'Content-Type: application/json' -d '{"quoteId":1}'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.5","title":"Collection not found","status":404,"detail":"Collection 999 does not exist."}
HTTP 404

### 11. Remove quote 1 -> 204
$ curl -X DELETE http://localhost:5282/api/collections/1/items/1

HTTP 204

### 12. Remove it again -> 404
$ curl -X DELETE http://localhost:5282/api/collections/1/items/1
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.5","title":"Quote not in collection","status":404,"detail":"Quote 1 is not in collection 1."}
HTTP 404


### 14. Added quotes 1..50 to collection 2: 50 of 50 returned 200

### 15. INVARIANT: 51st quote -> 400
$ curl -X POST http://localhost:5282/api/collections/2/items -H 'Content-Type: application/json' -d '{"quoteId":51}'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"instance":"/api/collections/2/items","errors":{"quoteId":["A collection can contain at most 50 quotes."]},"traceId":"0HNQKUVS8S0L9:00000001"}
HTTP 400

### 16. GET collection 1
$ curl -X GET http://localhost:5282/api/collections/1
{"id":1,"name":"Favourite Stoics","ownerId":"omkar","items":[]}
HTTP 200

```

## After the malformed-JSON fix (fresh database)

Run 1, request 13 returned HTTP 500 for malformed JSON (a pre-existing middleware bug, also on /api/quotes). Fixed in ExceptionHandlingMiddleware; re-run:

```text
### A. Create a collection
$ curl -X POST http://localhost:5282/api/collections -H 'Content-Type: application/json' -d '{"name":"Favourite Stoics","ownerId":"omkar"}'
{"id":1,"name":"Favourite Stoics","ownerId":"omkar","items":[]}
HTTP 201

### B. Add quote 1
$ curl -X POST http://localhost:5282/api/collections/1/items -H 'Content-Type: application/json' -d '{"quoteId":1}'
{"id":1,"name":"Favourite Stoics","ownerId":"omkar","items":[{"quoteId":1,"addedAt":"2026-12-08T06:54:34.507153Z"}]}
HTTP 200

### C. Add the same quote again -> 400 ProblemDetails
$ curl -X POST http://localhost:5282/api/collections/1/items -H 'Content-Type: application/json' -d '{"quoteId":1}'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"instance":"/api/collections/1/items","errors":{"quoteId":["Quote 1 is already in this collection."]},"traceId":"0HNQKV0DMT9V9:00000001"}
HTTP 400

### D. Malformed JSON on collections (was 500)
$ curl -X POST http://localhost:5282/api/collections -H 'Content-Type: application/json' -d '{"name":'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"The request could not be read.","status":400,"detail":"Check that the body is valid JSON with the expected fields.","instance":"/api/collections","traceId":"0HNQKV0DMT9VA:00000001"}
HTTP 400

### E. Malformed JSON on quotes (was 500)
$ curl -X POST http://localhost:5282/api/quotes -H 'Content-Type: application/json' -d '{"author":'
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"The request could not be read.","status":400,"detail":"Check that the body is valid JSON with the expected fields.","instance":"/api/quotes","traceId":"0HNQKV0DMT9VB:00000001"}
HTTP 400

```

## Concurrency

10 simultaneous `POST /api/collections/2/items` with different quotes: 10 x HTTP 200, 10 items stored. SQLite serialised the writes, so the Version concurrency check (`UPDATE "Collections" SET "Version" = @p0 WHERE "Id" = @p1 AND "Version" = @p2`) was in place but no 409 was triggered.
