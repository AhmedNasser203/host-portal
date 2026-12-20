# Host portal

A .NET 10 host platform: one place where people sign in once (SSO with OpenID Connect) and open many business
systems inside a shared shell. The portal also provides the cross-cutting pieces every system needs — logging,
tracing, audit, notifications, caching, error handling and common contracts — as internal NuGet packages.

```mermaid
flowchart LR
    Browser -- "cookie (BFF)" --> Host["Host portal<br/>shell + gateway"]
    Host -- "OIDC code + PKCE" --> Identity["Identity server<br/>(OpenIddict)"]
    Host -- "token exchange → JWT (aud=system-a)" --> A["System A<br/>modern API"]
    Host -- "HMAC-signed X-Portal-* headers" --> B["System B<br/>legacy app, own login"]
    Host -- "API key + user headers" --> C["System C<br/>API key only"]
    Host -- "token exchange → JWT (aud=leave-requests)" --> L["Leave requests<br/>demo business system"]
    A & B & C & L -- "audit events, notifications<br/>(client-credentials token)" --> Host
    Host -- "SignalR" --> Browser
```

## What is in the repository

| Path | What it is |
| --- | --- |
| `src/Identity/HostPortal.Identity` | Identity server built on **OpenIddict** (open source, no licence needed). Authorization code + PKCE, refresh tokens, client credentials and RFC 8693 token exchange. Login page, seeded clients, portal accounts and their admin API, staff sign-in with the company directory (Active Directory or LDAP), outside OpenID Connect providers for people outside the company, and account linking. |
| `src/Host/HostPortal.Host` | The host portal. Backend-for-frontend: the browser only holds an HTTP-only cookie, tokens stay on the server. Serves the shell (the fixed frame: menu, notifications bell, toasts, theme), which loads each system as a federated module or in an iframe, the YARP gateway at `/systems/{id}/…`, the central audit store, the admin pages' API and the SignalR notification hub. |
| `src/Systems/SystemA.Api` | Example of a modern system that trusts the identity server directly (JWT bearer). |
| `src/Systems/SystemB.Legacy` | Example of a legacy system with its own users and login form. The gateway's signed headers are translated into its own session. |
| `src/Systems/SystemC.Api` | Example of a system that only understands API keys. |
| `src/Systems/LeaveRequests.Api` | A realistic demo system, added the way the "Adding a new system" steps describe: employees ask for leave, approvers approve or reject, with its own database, rules, page, audit trail and notifications. |
| `src/Frontend` | The front ends (npm workspaces, Vue 3, TypeScript, Vite, Module Federation): the shell, the Leave requests module, and `portal-sdk` with the module contract and the iframe bridge for legacy systems. [Reading the front-end code](docs/ARCHITECTURE.md#reading-the-front-end-code-vue) is a short guide to how it is laid out. |
| `docs/ARCHITECTURE.md` | Diagrams of how the code fits together and how each request flows. |
| `src/BuildingBlocks/*` | The shared libraries, packaged as NuGet packages (see below). |
| `src/AppHost/HostPortal.AppHost` | .NET Aspire app host: runs everything plus Redis, with the dashboard for logs, traces and metrics. |
| `tools/HostPortal.DevCertificates` | Makes the certificates for the container run. |
| `tools/HostPortal.MockOidc` | A small OpenID Connect provider that plays an outside identity provider in the tests and the container demo. |
| `deploy/` | The Dockerfile, the container settings, and the demo directory's users (`deploy/ldap/directory.ldif`). |
| `tests/` | Unit tests and in-memory integration tests (sign-in, token exchange, System A, Leave requests). |

## Shared libraries

Each system adds one line, `builder.AddPortalServiceDefaults("system-x")`, and the packages it needs.

| Package | What it gives a system |
| --- | --- |
| `HostPortal.Common` | `Result`/`Error`, paging (`PageRequest`, `PagedResult`), `IUserContext`, shared claim, role, scope and header names, the manifest and notification contracts. No ASP.NET dependency. |
| `HostPortal.Exceptions` | One error format everywhere: RFC 7807 ProblemDetails with a stable `code`, `traceId` and `correlationId`. Typed exceptions (`NotFoundException`, `ValidationException`, …) and `Result.ToHttpResult()`. Internal details never leave the server outside Development. |
| `HostPortal.Logging` | Serilog with the system name, correlation id and user id on every line; one summary line per request. Correlation id is read from or added to `X-Correlation-Id` and passed on to outgoing HTTP calls. |
| `HostPortal.Tracing` | OpenTelemetry traces, metrics and logs (ASP.NET Core, HttpClient, runtime, plus the portal's own counters). Exported over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, which Aspire does for you. |
| `HostPortal.Caching` | `HybridCache` (in-memory + Redis when a `redis` connection string exists) with a key and tag convention, so a system or a user's entries can be cleared together. |
| `HostPortal.Security` | User context, JWT bearer setup for the portal's identity server, the signed-header scheme, the API key scheme and service tokens (client credentials) for system-to-portal calls. |
| `HostPortal.Audit` | `IAuditLogger` with one event format. Events go to a **transactional outbox** in the system's own database (saved with the business change) and a background dispatcher delivers them to the central store in the host, idempotently. Systems without a database get a small SQLite outbox. |
| `HostPortal.Notifications` | `INotificationService.SendAsync(...)` for in-app (SignalR, through the host) and email (SMTP, or logged when no SMTP server is configured). |
| `HostPortal.ServiceDefaults` | Puts it all together: logging, tracing, caching, exceptions, health checks (`/health`, `/alive`), service discovery, resilient HttpClient defaults and forwarded headers. |

Build the packages with `dotnet pack src/BuildingBlocks -o artifacts` (or the whole solution; the apps are not
packable) and push them to your internal feed. The version comes from `Directory.Build.props`.

## How a user reaches each kind of system

1. The user opens the portal. The host redirects to the identity server (code flow + PKCE), the user signs in once,
   and the host keeps the tokens next to its cookie session. The access token is refreshed before it expires.
2. The shell asks `/api/manifest` for the systems this user may open (each system has a required role) and shows
   them in the menu. A system opens in the shell at `/systems/{id}/`, on the portal's own origin.
3. The gateway checks the role again, removes anything the browser could use to pretend to be someone (portal
   cookies, `Authorization`, `X-Portal-*`, `X-Api-Key`), then signs the user in the way that system understands:

| Mode (`AuthMode`) | Example | How the user gets in | When to use it |
| --- | --- | --- | --- |
| `BearerToken` | System A | The gateway exchanges the user's portal token for a 5-minute token whose audience is only this system (RFC 8693 token exchange). The system validates it as a normal JWT. | New systems and any system you can change. The best option. |
| `TrustedHeaders` | System B | The gateway sends the user's id, name, email and roles in `X-Portal-*` headers with an HMAC-SHA256 signature and a timestamp. The system checks the signature, matches the user to its own account (by email here) and starts its normal session. Old or altered headers are rejected. | Legacy systems with their own user table and login form, where adding OIDC is not practical. |
| `ApiKey` | System C | The gateway adds the system's API key and, because that key is allowed to act for users, the user's id and roles. | Systems that only support API keys, such as bought products or simple internal services. |

Because every system is served from the portal's origin, the shell needs no CORS setup. State-changing calls
must carry an `X-CSRF` header (scripts send it; other sites cannot), except for systems with their own
antiforgery protection such as System B's forms.

Systems talk back to the portal with their own client-credentials token (scope `portal.internal`): audit events go
to `/internal/audit/events` and notifications to `/internal/notifications`. The audit store only accepts events
whose source system matches the calling client.

## Running it

A step-by-step guide in Arabic for a Windows machine, with what you should see after each step, a tour of every
feature and common problems, is in [HOW-TO-RUN.md](HOW-TO-RUN.md).

Prerequisites: .NET 10 SDK, Node.js 22 or later, and a trusted development certificate
(`dotnet dev-certs https --trust`).

Build the front ends first. This writes the shell into the host's `wwwroot` and the Leave requests module into its
system's `wwwroot` (both are build output and are not committed):

```bash
cd src/Frontend
npm ci
npm run build      # or: npm run watch, to rebuild on every change while the apps run
cd ../..
```

Until then the host shows a page that says the shell has not been built.

**With Aspire** (also starts Redis in a container, so Docker or Podman is needed):

```bash
dotnet run --project src/AppHost/HostPortal.AppHost
```

Open the dashboard link it prints, then the `host` resource's https URL.

**Without Aspire**, start each app in its own terminal (they use the ports in `launchSettings.json`; caching
works in memory only):

```bash
dotnet run --project src/Identity/HostPortal.Identity    # https://localhost:7001
dotnet run --project src/Host/HostPortal.Host            # https://localhost:7000
dotnet run --project src/Systems/SystemA.Api             # https://localhost:7101
dotnet run --project src/Systems/SystemB.Legacy          # https://localhost:7102
dotnet run --project src/Systems/SystemC.Api             # https://localhost:7103
dotnet run --project src/Systems/LeaveRequests.Api       # https://localhost:7104
```

Then open https://localhost:7000.

Demo users (Development only, password `Passw0rd!` for all):

| User | Roles | Sees |
| --- | --- | --- |
| `alice` | `portal-admin`, all system roles, `leave-requests-approver` | Every system, the audit log at `/api/audit`, and leave requests to approve |
| `bob` | `system-a-user`, `system-b-user`, `leave-requests-user` | Systems A, B and Leave requests (can ask for leave, cannot approve) |
| `carol` | `system-c-user` | System C |

System B's own login form also works when it is opened directly: `alice.b` or `bob.b`, password `Legacy1!`.

To try the demo system: sign in as `bob`, open **Leave requests** and ask for a few days off. Sign out, sign in as
`alice`, open **To approve** and approve it. Sign back in as `bob`: the bell shows the decision, the history shows
who approved it, and `/api/audit` (as alice) lists `leave.submitted` and `leave.approved` from `leave-requests`.

## Running in containers

`compose.yaml` runs the whole portal the way production would: every app in its own container, HTTPS between all of
them, PostgreSQL for every database, Redis, signing and cookie keys that survive restarts, and every setting and
secret from the environment. The containers run as `Compose`, not `Development`, so all production checks apply.
Docker with Compose v2 is the only prerequisite.

```bash
./deploy/new-env.sh        # once: writes .env with a random value for every secret (never commit it)
docker compose up --build -d
```

Then open https://portal.localhost:7000 (identity is https://identity.localhost:7001). Browsers send `*.localhost`
to this machine, and inside the network the same names point at the containers, so the identity server has one
address for browsers and for the apps.

The first run creates a private certificate authority, the server certificate, the identity server's signing and
encryption certificates and the key that encrypts cookie keys, all in the `certs` volume. To stop the certificate
warning, trust the CA once:

```bash
docker compose cp host:/certs/ca.crt ./portal-ca.crt
# then add portal-ca.crt to your browser's or system's trusted roots
```

Three ways to sign in are set up, all with the password `Passw0rd!`:

- **Company account** (the demo directory, `ldap` service): `dave` (portal admin and staff), `erin` (staff and
  approver), `frank` (staff). Their roles come from their groups in `deploy/ldap/directory.ldif`.
- **Partner sign-in** (the demo outside provider, `partner-idp` at https://idp.localhost:7300): pick Pat Partner or
  Sam Supplier on its page. The first time, the portal asks whether to link an existing account or start a new one.
- The demo users from Development (`alice`, `bob`, `carol` in `deploy/settings/identity.json`).

Remove the demo directory, the demo provider and the demo users for anything but a demo; see "Company sign-in".

One `deploy/Dockerfile` builds every app; it takes the project with `PROJECT` and `ASSEMBLY` build arguments, so a
pipeline can build the images without Compose. Behind a proxy that inspects TLS, give the build the proxy's CA as
a build secret named `extra_ca` (`docker build --secret id=extra_ca,src=/path/to/proxy-ca.crt ...`, or
`build.secrets` in a Compose override file) so npm and NuGet trust it.

`docker compose down` keeps the data; `docker compose down -v` also deletes the databases, keys and certificates.

### Databases

Each app picks its engine with `Database:Provider`:

| Value | Used for | Schema |
| --- | --- | --- |
| `Sqlite` (default) | A laptop and the tests. One file per app, nothing to install. | Created on start |
| `PostgreSql` | Containers and production. Connection string `ConnectionStrings:<name>` (`identity`, `portal`, `orders`, `legacy`, `leave`, `audit-outbox`). | The identity server and the host run their EF Core migrations on start; the demo systems create their tables |

PostgreSQL is the production choice because it is free and open source, runs the same in a container, on a VM or as
a managed service on every cloud, and has first-class EF Core and OpenIddict support. SQL Server would also work
through the same switch, with its own provider and migrations.

The connection strings in `compose.yaml` end with `Gss Encryption Mode=Disable`, because the runtime image has no
Kerberos library; leave it out if your PostgreSQL uses Kerberos and your image has `libgssapi-krb5-2`.

Set `Database:MigrateOnStart=false` to run migrations from a pipeline instead. After changing `IdentityDbContext` or
`PortalDbContext`, add a migration (a unit test fails until you do):

```bash
dotnet ef migrations add <Name> -p src/Identity/HostPortal.Identity -o Data/Migrations
dotnet ef migrations add <Name> -p src/Host/HostPortal.Host -o AuditStore/Migrations
```

### Settings that matter in production

| Setting | What it is |
| --- | --- |
| `ASPNETCORE_URLS`, `Kestrel:Certificates:Default:Path` and `:Password` | The HTTPS address and the server certificate |
| `Identity:SigningCertificate:*`, `Identity:EncryptionCertificate:*` | The identity server's token keys; it refuses to start without them outside Development |
| `DataProtection:Certificate:Path` and `:Password` | Encrypts the keys that protect cookies; required outside Development. `DataProtection:PreviousCertificate:*` keeps old keys readable after you rotate it |
| `DataProtection:KeysPath` | Where an app without its own database keeps those keys (System B). Apps on PostgreSQL keep them in their database |
| `Database:Provider`, `ConnectionStrings:*` | See above |
| `ConnectionStrings:redis` | Cache and SignalR backplane |
| `Gateway:KnownNetworks` / `Gateway:KnownProxies` | Where forwarded headers are trusted from (the gateway's network) |
| `Clients:*`, `ServiceClient:ClientSecret`, `Portal:Systems:<id>:*` | Client secrets, system addresses, System B's shared secret and System C's API key |
| `Ldap:*`, `ExternalSignIn:Providers:*` | The company directory and outside identity providers; see "Company sign-in" |
| `Portal:Roles` | Extra role names the admin pages offer; see "Administration" |

## Company sign-in

People sign in to the identity server, never to the portal itself, so every system gets the same single sign-on
whichever way they came in. Each person has one **portal account** in the identity server's database; their
**sign-ins** (the directory, an outside provider, a demo user) are linked to it. The account's id is the `sub` in
every token, so it stays the same however they sign in, and their roles are the roles of all their linked sign-ins,
refreshed each time they sign in.

### Staff: Active Directory or LDAP

```json
"Ldap": {
  "Enabled": true,
  "DisplayName": "Company account",
  "Host": "dc1.corp.example", "Port": 636, "Security": "Ldaps",
  "BindDn": "CN=svc-portal,OU=Service Accounts,DC=corp,DC=example",
  "BindPassword": "(from the secret store)",
  "BaseDn": "OU=Staff,DC=corp,DC=example",
  "GroupRoles": [
    { "Group": "Portal Admins", "Roles": [ "portal-admin" ] },
    { "Group": "CN=Finance,OU=Groups,DC=corp,DC=example", "Roles": [ "system-a-user" ] }
  ],
  "DefaultRoles": [ "leave-requests-user" ]
}
```

The defaults fit Active Directory: users are found by `sAMAccountName`, the account is tied to the stable
`objectGUID`, and groups come from `memberOf`. For OpenLDAP set `UserFilter` (for example
`(&(objectClass=inetOrgPerson)(uid={0}))`), `IdAttribute` `entryUUID`, `UserNameAttribute` `uid`, and, without the
`memberOf` overlay, `GroupSearchBase` and `GroupFilter` (`(&(objectClass=groupOfNames)(member={0}))`), as
`deploy/settings/identity.json` does. A group in `GroupRoles` is either a full DN or just its CN.

The identity server signs in the usual two-step way: the service account (`BindDn`, read-only is enough) finds
exactly one user, then a second connection binds as that user with the password they typed. The typed user name is
escaped before it goes into the search filter, an empty password is refused before it reaches the directory (LDAP
would accept it as an anonymous bind), and the server's certificate must be valid. `Security` is `Ldaps` or
`StartTls`; `None` sends passwords in clear text and is refused outside Development. If the directory cannot be
reached, people see that, not "wrong password". The first time someone signs in, an account is made for them
(`CreateAccounts`, on by default).

### Outside users: OpenID Connect providers

```json
"ExternalSignIn": {
  "Providers": [
    {
      "Name": "partners", "DisplayName": "Partner sign-in",
      "Issuer": "https://login.partner.example/",
      "ClientId": "host-portal", "ClientSecret": "(from the secret store)",
      "CreateAccounts": true,
      "ClaimRoles": [ { "Value": "partner", "Roles": [ "system-a-user" ] } ]
    }
  ]
}
```

Each provider gets a "Sign in with …" button on the login page. Register
`https://<identity server>/callback/login/<Name>` as the redirect address at the provider. The identity server
(OpenIddict's client) uses the code flow with PKCE, reads the provider's discovery document, and validates its
tokens; `ClaimRoles` maps values of the provider's `RoleClaim` (default `roles`) to portal roles, and
`DefaultRoles` are added for everyone from that provider.

The first time someone comes from a provider, nothing is assumed: they either sign in to an account they already
have (which links the two) or, if `CreateAccounts` is on, continue as a new user. For a provider you trust to check
email addresses, `AutoLinkByVerifiedEmail` links them straight away to the one active account with that verified
email; if two accounts share the address, the person is asked instead.

### Linking and unlinking

Under **Sign-in methods** in the portal's top bar (`/account/links` on the identity server) people see how they sign
in, link the directory or another provider, and remove one; the last one cannot be removed. A sign-in belongs to one
account only. Every account creation, link, unlink and sign-in, successful or not, is an audit event
(`account.created`, `account.linked`, `account.unlinked`, `user.sign_in`) with the source and, for failures, the
reason.

### Wrong passwords

Password sign-in has two limits, set under `SignInLimits` on the identity server. They cover the login page, the
link page and linking the directory on the account page.

| Setting | Default | What it does |
|---|---|---|
| `MaxFailures` | `5` | Wrong passwords for one user name, within `FailureWindow` (15 minutes), that lock it. `0` turns the lock off. |
| `LockoutDuration` | `00:15:00` | How long a locked user name is refused, even with the right password. |
| `PerClientPermitLimit` | `30` | Passwords one client address may post per `PerClientWindow` (1 minute), whatever user names it tries. Over it, the address gets `429 Too Many Requests` with `Retry-After`. `0` turns it off. |

The lock is on the user name, not on the person's address, so guessing from many addresses is stopped as well. Case
and spaces around the name do not matter. The right password clears earlier wrong ones. A locked name is refused
before the directory is asked, so keep `MaxFailures` below the directory's own lockout threshold: the portal then
stops guessing before Active Directory locks the person out of everything. The lock ends by itself; anyone can lock
a name by guessing at it, which is why it is short.

The counts live in the distributed cache, so with Redis (`ConnectionStrings:redis`) every identity server instance
sees the same lock; without it each instance counts on its own. Each lock is an audit event (`user.locked_out`), and
every refused sign-in is a failed `user.sign_in` with the reason. The per-address limit reads the address after the
forwarded headers, so behind a load balancer trust those headers from the balancer only (`Gateway:KnownNetworks`),
and raise `PerClientPermitLimit` if many people sign in from one company address.

## Administration

People with the `portal-admin` role get an **Administration** link in the shell's menu (`#/admin`). It has three
pages:

- **Systems**: rename a system, change its description, icon and place in the menu, change the role needed to open
  it (or open it to anyone signed in), and switch it off. A switched-off system leaves the menu and the gateway
  refuses its requests. **Back to configured** drops the changes. Only what differs from `Portal:Systems` is stored
  (table `system_settings` in the portal database); where a system lives, how it signs people in and its secrets
  stay in configuration, and the page shows whether a secret is set but never the secret.
- **People**: find an account by name, user name or email, see how it signs in, remove a sign-in (not the last
  one), switch the account off, and give or take away roles. Roles given here are kept on the account
  (`account_role_grants` in the identity database) beside the roles that come from the directory or a provider,
  which still follow the directory. An admin cannot switch off their own account or take away their own admin role.
- **Activity**: the central audit store, newest first, filtered by system, action or person.

The host calls the identity server's account API (`/api/admin/accounts`) with a short-lived token it gets by
exchanging the admin's own token, so the identity server checks the admin role itself and records who made each
change. Every change is an audit event: `system.settings_changed`, `system.settings_reset`,
`account.access_changed` and `account.unlinked`.

When changes take effect:

- System changes apply at once on the instance that made them, and on other host instances within 30 seconds.
- A role given or taken away reaches the person's open portal session on their next request, without signing in
  again. The host also tells their open shell over SignalR (`access-changed`), so the shell can call
  `POST /api/session/refresh` and read its menu again at once.
- Switching an account off revokes its tokens: it cannot sign in, and its open portal session ends on its next
  request.
- With more than one host instance, these are immediate only with the shared Redis cache (`ConnectionStrings:redis`)
  and SignalR reaching every instance. Otherwise a session on another instance picks up the change when its access
  token is next refreshed (15 minutes at most), because each refresh also reads the account again.

`Portal:Roles` lists extra role names to offer on these pages besides the ones systems already need. The system id
`admin` is reserved for the admin pages.

## Adding a new system

1. **Choose the sign-in mode.** Prefer `BearerToken`. Use `TrustedHeaders` for a legacy system that keeps its own
   users, and `ApiKey` only when the system supports nothing else.
2. **Register it in the identity server** (`src/Identity/HostPortal.Identity/appsettings.json`):
   - add a service client `{ "ClientId": "system-x-service", "ClientSecret": "..." }` under `Clients:Services`, so it
     can send audit events and notifications;
   - for `BearerToken`, add `{ "Audience": "system-x", "Scope": "system-x.api", "DisplayName": "System X" }` to
     `Clients:ApiResources`. The scope and audience are registered and granted to the portal from there, with no
     code change;
   - give the users who need it the role (`system-x-user`) in your user store.
3. **Register it in the host** under `Portal:Systems` (`src/Host/HostPortal.Host/appsettings.json`):

   ```json
   "system-x": {
     "Name": "System X",
     "Description": "What people do there",
     "Icon": "box",
     "Destination": "https://system-x.internal",
     "RequiredRole": "system-x-user",
     "AuthMode": "BearerToken",
     "Audience": "system-x",
     "Scope": "system-x.api"
   }
   ```

   `Icon` is one of `orders`, `archive`, `reports`, `calendar`, `people`, `document` or `box`.
   For `TrustedHeaders` set `SharedSecret` (32+ random characters, from your secret store); for `ApiKey` set `ApiKey`.
   The system then appears in the menu of everyone with the role and is reachable at `/systems/system-x/`.
4. **In the system**, reference the packages and add:

   ```csharp
   builder.AddPortalServiceDefaults("system-x");
   builder.AddPortalAudit<MyDbContext>("system-x");          // or AddPortalAudit("system-x") without a database
   builder.AddPortalNotifications("system-x");
   builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
       .AddPortalJwtBearer(builder.Configuration, builder.Environment, "system-x");   // BearerToken
   //  .AddPortalTrustedHeaders(o => { o.SystemId = "system-x"; o.SharedSecret = ...; }) // TrustedHeaders
   //  .AddPortalApiKeys(o => ...)                                                      // ApiKey
   ...
   app.UsePortalForwardedHeaders();   // so links include /systems/system-x
   app.UsePortalDefaults();
   ```

   and call `modelBuilder.AddPortalAuditOutbox()` in the DbContext. Configure `Identity:Authority`,
   `ServiceClient` (`Authority`, `ClientId`, `ClientSecret`), `Audit:CentralStoreUrl` and `Notifications:HostUrl`.
5. **Use relative URLs** in the system's pages (`api/orders`, not `/api/orders`) so they work under
   `/systems/system-x/`, and send `X-CSRF: 1` on script calls that change data.

**Its user interface.** By default the shell shows the system's pages in an iframe at `/systems/system-x/`. To
let the page use the portal's theme, toasts, navigation and frame height, add one script tag to its layout:
`<script src="/portal-bridge/v1.js" defer></script>` (see System B). To make it a real micro-frontend instead,
build it with Module Federation, expose a `mount(element, context)` module (see
`src/Frontend/apps/leave-requests`), serve its build from the system, and add to its `Portal:Systems` entry:

```json
"Frontend": { "Type": "Federated", "RemoteEntry": "/remoteEntry.js", "RemoteName": "system_x", "ExposedModule": "./mount" }
```

The contract and the bridge protocol are described in
[docs/ARCHITECTURE.md, section 10](docs/ARCHITECTURE.md#10-micro-frontends-modules-and-the-iframe-bridge).

The three example systems are the reference for each mode. `LeaveRequests.Api` is a complete worked example:
it was added with only these five steps (configuration in the identity server, the host and the AppHost, and no
code change in the portal).

## Tests

```bash
dotnet test
cd src/Frontend && npm test && npm run typecheck
```

End-to-end tests drive a real browser against the running portal (start it as above, then):

```bash
cd src/Frontend
npx playwright install chromium     # once
PORTAL_URL=https://localhost:7000 npm run e2e
# against the container run, with the demo directory and partner provider:
COMPANY_SIGNIN=1 PORTAL_URL=https://portal.localhost:7000 NODE_EXTRA_CA_CERTS=./portal-ca.crt npm run e2e
```

- **Unit tests**: results and paging, header signing (tampering, replay, wrong system), the API key and signed-header
  schemes, ProblemDetails, the gateway's cookie and header stripping, menu filtering and return URLs.
- **Integration tests** run the real identity server and System A in memory: discovery, a full code + PKCE
  sign-in, token exchange, System A accepting the exchanged token and refusing the portal token, a missing role,
  and a service client that may not exchange user tokens. The Leave requests tests sign real users in, exchange their
  tokens as the gateway does, and check the request, approval and notification flow and its rules (field errors,
  overlapping dates, balance, approvers only, no self-approval, portal token and missing role refused).
- **Company sign-in tests** run real OpenID Connect providers in memory beside the identity server: staff sign in
  with the directory and get roles from their groups, a wrong password and a directory outage are told apart, a
  partner starts a new account and keeps it next time, another links an existing account by signing in to it, a
  provider trusted for verified emails links automatically, and people link and remove sign-ins on their account
  page but keep the last one, with audit events. Five wrong passwords lock the user name, even for the right
  password, without touching anyone else, and the right password clears earlier wrong ones. Unit tests cover
  filter escaping, group and claim mapping, the account rules (create, link, one account per sign-in, refreshed
  roles, switched-off accounts) and SQLite files gaining new tables. The sign-in limit tests cover locking, the window, the lock ending, the reset, user names
  in any case, turning it off, and the per-address limit (posts only, one bucket per address).
- **Production setup tests**: the PostgreSQL migrations match the identity and portal models, the database engine
  and its errors come from configuration, cookie keys must be stored and encrypted outside Development and are read
  back after a restart, forwarded headers are trusted only from known networks, and HSTS is sent outside Development.
- **Administration tests**: only admins with the exchanged admin token reach the account API, an admin gives roles
  and new tokens carry them, a switched-off account cannot refresh or sign in, an admin cannot
  switch off their own account, and through the host an admin hides a system from the menu and the gateway, opens
  one to everyone and moves it, puts it back, needs the CSRF header, never sees a secret, and manages accounts with
  their own token, with audit events for each. Unit tests cover role names, merging settings with configuration,
  storing only what differs, and revoking tokens when an account is switched off.
- **Front-end unit tests** (Vitest, with `@vue/test-utils` for components): safe paths and hash routes, the bridge's
  message parsing, origin and window checks, theme sanitizing, both ends of the bridge talking to each other, the
  admin pages saving with the CSRF header and refusing bad role names, and the Leave requests module mounting in its
  shadow root, following the shell's path and cleaning up when unmounted.
- **End-to-end tests** (Playwright): Leave requests mounted as a federated module sharing the shell's Vue, its
  tabs in the address with back and deep links, its toast and the server's live notification, the theme reaching
  the module and the iframes, System B's resize, toast and link to another system through the bridge, System A as a
  plain iframe, and a user seeing only their own systems. With `COMPANY_SIGNIN=1` against the container run, they
  also sign in with the demo directory (and a wrong password) and with the demo partner provider, and an admin
  renames a system and puts it back, finds a person, and someone who is not an admin sees no Administration link.

### Continuous integration

`.github/workflows/ci.yml` runs on every pull request to `main`, on every push to `main`, and by hand from the
Actions tab. Three jobs:

| Job | What it runs |
|---|---|
| .NET build and tests | `dotnet build` and `dotnet test` (unit and in-memory integration tests) in Release; the test results are kept as an artifact |
| Front-end checks and build | `npm ci`, the type check, the Vitest unit tests and the production build of the shell and modules |
| End-to-end tests | after the two jobs above pass: builds the images, starts `compose.yaml` with fresh secrets, and runs every Playwright test against it with `COMPANY_SIGNIN=1`; on failure it prints the container logs and keeps Playwright's screenshots and traces |

A newer push to the same pull request cancels the run still in progress. To stop a pull request from merging while
CI is red, make the three jobs required checks for `main` (Settings > Branches > branch protection rule).

## Before production

- Replace every value marked `dev` or `change-me` in `appsettings.Development.json`; keep secrets in a secret
  store, never in source control. Demo users and seeded secrets exist only in Development configuration and in
  the container demo's `deploy/settings/identity.json`.
- Give the identity server real signing and encryption certificates (`Identity:SigningCertificate`,
  `Identity:EncryptionCertificate`); it refuses to start without them outside Development.
- Point `Ldap:*` at your directory with a read-only service account over LDAPS, register your outside providers
  under `ExternalSignIn`, and remove the demo users (`Users`), the demo directory and the demo provider.
- Give `portal-admin` only to the few people who manage the portal, through a directory group (`Ldap:GroupRoles`)
  rather than on the admin pages, so it follows the directory.
- Run on PostgreSQL (`Database:Provider=PostgreSql`, see "Running in containers"), with backups, and Redis for
  caching and as the SignalR backplane when you run more than one host instance.
- Use certificates from your own CA or a public one instead of the generated ones, and keep their passwords and
  every other secret in a secret store that sets the environment variables; `.env` is for a local run only.
- Set `Gateway:KnownNetworks` (or `Gateway:KnownProxies`) in the systems to the gateway's network so forwarded
  headers are only trusted from it, and keep the systems reachable only from that network.
