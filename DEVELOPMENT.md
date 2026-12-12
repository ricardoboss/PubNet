# Developing PubNet

[Back to PubNet](README.md)

## Local setup

Install Docker with Compose and the .NET SDK specified in [global.json](global.json). From the repository root:

```bash
docker compose -f src/docker-compose.yml up -d database
dotnet dev-certs https --trust
dotnet tool restore
dotnet restore
```

The development database is PostgreSQL on port `5432`, with database, username, and password all set to `pubnet`. You can use your own PostgreSQL instance by setting the API and worker connection strings instead.

The Compose file also provides optional `seq` and `mta` services for logs and test email. Add those service names to the start command to use Seq at <http://localhost:5380> and Mailpit at <http://localhost:8025>.

## Run and debug

Run the API and frontend in separate terminals:

```bash
dotnet run --project src/PubNet.API --launch-profile https
dotnet watch --project src/PubNet.Frontend run --launch-profile https
```

Open <https://localhost:7029> and complete first-time setup. The debug frontend calls the API at <https://localhost:7171/api/>. Run `dotnet run --project src/PubNet.Worker` in another terminal if you need package analysis or housekeeping. Any IDE that supports the SDK can debug these projects.

## Architecture

- **PubNet.API** implements the hosted package API used by `dart pub`.
- **PubNet.Frontend** is the Blazor WebAssembly interface.
- **PubNet.Worker** analyzes packages and handles background housekeeping.

## Tests and database migrations

Run `dotnet test` from the repository root.

The database uses Entity Framework Core migrations. From `src/PubNet.Database`, use `dotnet ef migrations add <name>` to add a migration or `dotnet ef database update` to apply pending migrations to the local development database.
