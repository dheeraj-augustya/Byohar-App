# Shagun API

The server of Shagun, an app for Indian weddings: guests, ceremonies, shagun (cash and gifts), invitation cards, photos, the printed Shagun book and the admin panel's data.

ASP.NET Core 10 (LTS), EF Core with SQL Server, MediatR 12 and an optional Redis cache.

```powershell
cd Byohar
$env:ConnectionStrings__Default = 'Server=(localdb)\MSSQLLocalDB;Database=Byohar;Trusted_Connection=True;Encrypt=False;TrustServerCertificate=True;'
dotnet run --project Byohar.Api --launch-profile http     # http://localhost:5012/swagger
dotnet test Byohar.Tests                                  # needs LocalDB and Chrome
```

| Folder | What's in it |
| --- | --- |
| `Byohar.Api` | Controllers, start-up, middleware, and services that need the web server |
| `Byohar.Application` | Requests, handlers, rules and mappings (`Mappings/EntityMappings.cs`) |
| `Byohar.Domain` | Database entities |
| `Byohar.Infrastructure` | Sign-in, roles, email, PDF printing |
| `Byohar.Persistance` | `ApplicationDbContext`, repositories, migrations |
| `Byohar.Shared` | Result types and constants |
| `Byohar.Tests` | All tests |

- Package versions are in one place: `Directory.Packages.props`. A `.csproj` names a package without a version.
- **MediatR stays on 12.x.** Newer versions need a paid licence for some companies.
- `GET /health/live` says the server is running; `GET /health/ready` also checks the database.
- The `Dockerfile` builds the server image. The workspace's `docker-compose.yml` runs everything together.
