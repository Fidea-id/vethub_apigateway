# VetHubAPI configuration

Runtime configuration is loaded from the normal ASP.NET Core configuration providers. For a quick production migration, place `appsettings.Production.json` beside the published DLLs and run the application with `ASPNETCORE_ENVIRONMENT=Production`.

The current web executable consumes the Hangfire, JWT, endpoint, CORS, dashboard, and external API settings. The `Infrastructure` project in this repository is legacy and is not referenced by the current web executable; its `AppDb` and `Smtp` settings are retained for future wiring.

The production file contains credentials and is intentionally ignored by Git. Restrict its filesystem permissions and do not commit it.

The same values can later be supplied through environment variables or a deployment secret store:

```text
ConnectionStrings__Hangfire
Jwt__Key
Hangfire__Dashboard__Username
Hangfire__Dashboard__Password
ExternalApis__GoApiKey
```

Credentials that were previously committed in source control should be rotated after the migration.
