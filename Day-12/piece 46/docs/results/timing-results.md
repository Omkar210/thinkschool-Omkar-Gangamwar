# Timing: EF Core against Dapper, collection page query

- Run at: 2026-12-19 05:25 UTC
- Machine: Microsoft Windows 10.0.26300, 16 logical processors, .NET 10.0.15
- Build: Release
- Database: SQL Server 2022 in a local Docker container (Testcontainers), same machine
- Per round and size: 300 warm-up calls, then 2000 timed calls of each version, interleaved; 500 calls for the allocation pass
- Timed: only `HandleAsync` (a fresh DI scope / DbContext per call, created before the stopwatch starts)

| Round | Quotes | Version | mean ms | p50 ms | p95 ms | p99 ms | min ms | KB allocated per call |
|---|---|---|---|---|---|---|---|---|
| 1 | 5 | EF Core | 3.21 | 2.93 | 4.68 | 7.69 | 2.30 | 165.5 |
| 1 | 5 | Dapper | 2.61 | 2.42 | 3.74 | 5.57 | 1.84 | 109.2 |
| 1 | 50 | EF Core | 3.18 | 3.00 | 4.09 | 5.69 | 2.53 | 198.1 |
| 1 | 50 | Dapper | 3.05 | 2.90 | 3.95 | 5.27 | 2.42 | 128.0 |
| 2 | 5 | EF Core | 2.83 | 2.67 | 3.66 | 4.87 | 2.25 | 165.5 |
| 2 | 5 | Dapper | 2.30 | 2.20 | 3.05 | 3.98 | 1.83 | 109.2 |
| 2 | 50 | EF Core | 3.16 | 2.97 | 4.12 | 5.79 | 2.62 | 198.2 |
| 2 | 50 | Dapper | 3.05 | 2.87 | 4.00 | 5.47 | 2.54 | 128.0 |
| 3 | 5 | EF Core | 2.73 | 2.60 | 3.54 | 5.06 | 2.10 | 165.5 |
| 3 | 5 | Dapper | 2.23 | 2.13 | 2.98 | 3.93 | 1.69 | 109.2 |
| 3 | 50 | EF Core | 3.18 | 3.00 | 4.11 | 5.70 | 2.58 | 198.2 |
| 3 | 50 | Dapper | 3.05 | 2.89 | 3.97 | 5.36 | 2.52 | 128.0 |

EF time divided by Dapper time (above 1 means Dapper is faster):

| Round | Quotes | p50 ratio | p99 ratio | allocation ratio |
|---|---|---|---|---|
| 1 | 5 | 1.21x | 1.38x | 1.52x |
| 1 | 50 | 1.03x | 1.08x | 1.55x |
| 2 | 5 | 1.22x | 1.22x | 1.52x |
| 2 | 50 | 1.04x | 1.06x | 1.55x |
| 3 | 5 | 1.22x | 1.29x | 1.52x |
| 3 | 50 | 1.04x | 1.06x | 1.55x |
