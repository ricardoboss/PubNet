# Hosting PubNet

[Back to PubNet](README.md)

> **Note**
>
> In case you only need a simple, privately hosted pub package API, the API project alone is sufficient.

When you are ready to deploy `PubNet`, you may want to review the `OpenRegistration` setting in the `backend-appsettings.json` to toggle whether anyone is able to register an account.
This setting, and the other [instance settings](#instance-settings), can also be changed at runtime in the admin backend.

## Administration

Admins get an `Administration` entry in the navigation bar, leading to `/admin`, where they can change the
[instance settings](#instance-settings) and promote or demote authors.
The same operations are available through the API:

| Endpoint                           | Description                                |
|------------------------------------|--------------------------------------------|
| `GET /api/admin/settings`          | The settings and their effective values    |
| `PATCH /api/admin/settings`        | Change settings                            |
| `GET /api/admin/authors`           | All authors, including their roles         |
| `POST /api/admin/authors/{u}/role` | Promote (`1337`) or demote (`0`) an author |

Admins may also discontinue, retract and delete packages they do not own, using the regular package endpoints.

The last remaining admin cannot be demoted or delete their account — promote someone else first.
Since the first-time setup cannot be repeated, an instance without admins could never be administered again.

Roles are checked against the database on every request, so a demotion takes effect immediately instead of when
the author's token expires.

## Instance settings

Settings saved in the dashboard override `appsettings.json`. Environment variables take precedence,
appear as read-only in the dashboard, and cannot be changed through the admin API. They apply immediately, without a restart, and currently are:

| Key                      | Description                                   |
|--------------------------|-----------------------------------------------|
| `OpenRegistration`       | Whether anyone is able to register an account |
| `HostedUpstream:BaseUrl` | See [Hosted upstream](#hosted-upstream)       |

Everything else — connection strings, `Jwt:*`, `AllowedOrigins`, the package storage path — stays deployment
configuration and can only be changed in the configuration files or the environment.
Clearing a setting in the admin backend deletes its row and falls back to the value from the configuration files.

## Authentication

`PubNet` is a private package host: reading packages and authors requires an account, not just publishing.
Every package and author endpoint is authenticated, including the version listing and the archive download that `dart pub get` uses.

Consumers therefore need a token for the instance:

```bash
dart pub token add https://pubnet.example.com
```

The `dart pub` client handles this on its own: it sends the token when resolving a package, and when it receives a `401` while downloading an archive it retries the request with the token.
For CI, `dart pub token add <url> --env-var PUB_TOKEN` reads the token from the environment instead of storing it on disk.

> **Note**
>
> Because reads are authenticated, closing registrations (`OpenRegistration: false`) is what actually keeps an instance private.
> The first-time setup creates the administrator account; further accounts are created by registration.

## Hosted upstream

`PubNet` can fall back to an upstream hosted repository for package metadata and archives that are not stored locally.

- The default upstream is `https://pub.dev/api/`.
- You can point it at `unpub` by setting `HostedUpstream:BaseUrl` to the upstream API base URL, for example `https://unpub.example.com/api/`.
- Environment variables override JSON configuration in ASP.NET Core, so Docker deployments can use `HostedUpstream__BaseUrl`.
- Leave the value unset to use the default. An explicit value must be an absolute HTTP or HTTPS API URL; invalid values fail startup validation.

Example values:

```json
{
  "HostedUpstream": {
    "BaseUrl": "https://unpub.example.com/api/"
  }
}
```

```bash
export HostedUpstream__BaseUrl="https://unpub.example.com/api/"
```

Important behavior notes:

- The upstream URL must be the API base URL, not just the site root.
- `PubNet` still stores and manages its own local packages, authors, and permissions.
- Only package lookups and archive fallback use the upstream. Package list pages and author data remain local to `PubNet`.
- Mirrored metadata is served by `PubNet` and is authenticated like every other package lookup, so which upstream packages an instance has looked up is not readable without an account.
- The mirrored archive endpoint requires authentication, but `PubNet` redirects the download to the upstream. The client fetches those public bytes from the upstream without a `PubNet` token.
  That content is public upstream anyway and is not hosted by `PubNet`, so this only applies to packages that are not stored locally.
  Archives of locally published packages are served by `PubNet` and stay authenticated.

## Using `docker-compose.yml`

<details>
  <summary><code>docker-compose.yml</code> template</summary>

Create a `docker-compose.yml` with the following contents:

```yaml
volumes:
  postgres_data:
  pubnet_packages:
  caddy_data:
  caddy_config:

services:
  database:
    image: postgres:18
    restart: always
    environment:
      POSTGRES_USER: "pubnet"
      POSTGRES_PASSWORD: "pubnet"
    volumes:
      - postgres_data:/var/lib/postgresql

  backend:
    image: ghcr.io/ricardoboss/pubnet/api:main
    restart: always
    volumes:
      - "./backend-appsettings.json:/app/appsettings.Production.json"
      - "pubnet_packages:/app/packages"
    depends_on:
      - database
      - caddy

  worker:
    image: ghcr.io/ricardoboss/pubnet/worker:main
    restart: always
    volumes:
      - "./worker-appsettings.json:/app/appsettings.Production.json"
      - "pubnet_packages:/app/packages"
    depends_on:
      - database

  frontend:
    image: ghcr.io/ricardoboss/pubnet/frontend:main
    restart: always
    depends_on:
      - backend
      - caddy

  # you can choose any reverse proxy you want, Caddy is not required
  caddy:
    image: caddy
    restart: always
    volumes:
      - "./Caddyfile:/etc/caddy/Caddyfile"
      - "caddy_data:/data"
      - "caddy_config:/config"
    ports:
      - "80:80"
      - "443:443"
      - "443:443/udp"
```

</details>

> **Note**
>
> In this example, caddy is used as a reverse-proxy.
>
> You can also host the backend and frontend on different ports, and publish them directly, removing the need to configure a reverse proxy entirely.

<details>
  <summary>Reverse proxy configuration (<code>Caddyfile</code>)</summary>

The API image listens on port `8080` by default; the frontend image still listens on `80`. When upgrading an existing deployment using Caddy, change the backend upstream from `backend:80` to `backend:8080`. Leave the frontend upstream unchanged.

If you put a CDN in front of PubNet, let it honor the origin cache headers for the HTML shell, `/_framework/blazor.webassembly.js`, and `/_framework/dotnet.js`. Do not override these URLs with a fixed cache lifetime: old bootstrap files can reference assets removed by a deploy. If that happens, purge both bootstrap URLs and hard-refresh the browser.

```Caddyfile
:80 {
    reverse_proxy /api/* backend:8080
    reverse_proxy /* frontend:80
}
```
</details>

<details>
  <summary><code>backend-appsettings.json</code> template</summary>

```json
{
  "AllowedOrigins": [
    "http://localhost"
  ],
  "Frontend": {
    "BaseUrl": "http://localhost"
  },
  "ForwardedHeaders": {
    "KnownProxies": [],
    "KnownNetworks": []
  },
  "ConnectionStrings": {
    "PubNet": "Host=database;Database=pubnet;Username=pubnet;Password=pubnet"
  },
  "Jwt": {
    "Issuer": "http://localhost",
    "Audience": "http://localhost",
    "SecretKey": "GenerateASecureKey!"
  },
  "PackageStorage": {
    "Path": "./packages"
  },
  "HostedUpstream": {
    "BaseUrl": "https://pub.dev/api/"
  },
  "OpenRegistration": true,
  "SmtpAccount": {
    "Host": "localhost",
    "Port": 1025,
    "TLS": false,
    "Login": "myMtaLogin",
    "Password": "myMtaPassword"
  }
}

```

`Frontend:BaseUrl` is the public URL of the frontend. Links in e-mails (e.g. password resets) point there, so it is required.

`ForwardedHeaders` lists the reverse proxies whose `X-Forwarded-*` headers are trusted (IP addresses in `KnownProxies`, CIDR ranges in `KnownNetworks`); headers from anyone else are ignored. Only loopback is trusted by default, so add your proxy here, e.g. `"KnownNetworks": ["172.16.0.0/12"]` when it runs in the same Docker network.

</details>

<details>
  <summary><code>worker-appsettings.json</code> template</summary>

Add a `worker-appsettings.json`:

> You could use the same appsettings for the worker and the backend as their options shouldn't interfere.

```json
{
  "ConnectionStrings": {
    "PubNet": "Host=database;Database=pubnet;Username=pubnet;Password=pubnet"
  },
  "PackageStorage": {
    "Path": "./packages",
    "PendingMaxAge": "00:05:00"
  }
}

```

</details>

<details>
  <summary>Docker environment variable override</summary>

If you do not want to store the upstream in `backend-appsettings.json`, set it directly in the backend container environment:

```yaml
services:
  backend:
    image: ghcr.io/ricardoboss/pubnet/api:main
    environment:
      HostedUpstream__BaseUrl: "https://unpub.example.com/api/"
```

Leave `HostedUpstream__BaseUrl` unset to use the default upstream.
</details>

Finally, start your own `PubNet` using

```bash
docker compose up -d
```

and access it at [http://localhost](http://localhost).

## Other approaches

It _should_ be possible to host the API using IIS, but it is not supported.

Same goes for the Worker: it _should_ be possible to run it as a Windows service/systemd unit, but is not supported.

The frontend can be hosted from anywhere, as long as the `backend-appsettings.json` contains the domain to allow CORS.
