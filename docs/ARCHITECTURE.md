# Architecture and code flow

This document draws how the host portal's code fits together and what happens, step by step, when someone signs
in, opens a system, and does something there. Every diagram matches the code in this repository; the file that
does each step is named next to it. GitHub draws the diagrams, and so do most editors with a Mermaid preview.

Contents

1. [The big picture](#1-the-big-picture)
2. [Projects and what depends on what](#2-projects-and-what-depends-on-what)
3. [Signing in once (OIDC code flow with PKCE)](#3-signing-in-once-oidc-code-flow-with-pkce)
4. [Opening the shell and the menu](#4-opening-the-shell-and-the-menu)
5. [A request through the gateway](#5-a-request-through-the-gateway)
6. [How each kind of system signs the user in](#6-how-each-kind-of-system-signs-the-user-in)
7. [The demo system end to end: a leave request](#7-the-demo-system-end-to-end-a-leave-request)
8. [The shared libraries at work](#8-the-shared-libraries-at-work)
9. [Running it: Aspire and ports](#9-running-it-aspire-and-ports)
10. [Micro-frontends: modules and the iframe bridge](#10-micro-frontends-modules-and-the-iframe-bridge)
11. [Production setup: containers, databases and keys](#11-production-setup-containers-databases-and-keys)
12. [Company sign-in: the directory, outside providers and linked accounts](#12-company-sign-in-the-directory-outside-providers-and-linked-accounts)
13. [Administration: systems, people and activity](#13-administration-systems-people-and-activity)

---

## 1. The big picture

The browser only ever talks to the host portal, on one origin. The host keeps the user's tokens on the server
(backend for frontend), shows the shell, and forwards `/systems/{id}/…` to each system through the YARP gateway,
signing the user in the way that system understands. Systems call back to the host with their own service token
to store audit events and push notifications.

```mermaid
flowchart LR
    subgraph Browser
        Shell["Shell (Vue)<br/>menu, bell, toasts,<br/>federated modules and iframes"]
    end

    subgraph Host["Host portal (HostPortal.Host)"]
        BFF["Cookie session + tokens<br/>Auth/AuthenticationSetup.cs"]
        API["/api/me, /api/manifest<br/>Endpoints/PortalEndpoints.cs"]
        GW["YARP gateway /systems/{id}<br/>Gateway/GatewaySetup.cs"]
        Internal["/internal/audit/events<br/>/internal/notifications<br/>Endpoints/InternalEndpoints.cs"]
        Store[("Central audit store<br/>SQLite")]
        Hub["SignalR hub<br/>/hubs/notifications"]
    end

    Identity["Identity server<br/>OpenIddict<br/>HostPortal.Identity"]
    Redis[("Redis<br/>HybridCache level 2")]

    A["System A<br/>JWT bearer"]
    L["Leave requests<br/>JWT bearer"]
    B["System B<br/>legacy, own login"]
    C["System C<br/>API key"]

    Shell -- "HTTP-only cookie" --> BFF
    BFF --> API
    BFF --> GW
    BFF -. "code + PKCE, refresh" .-> Identity
    GW -. "token exchange" .-> Identity
    GW -- "Bearer token, aud=system-a" --> A
    GW -- "Bearer token, aud=leave-requests" --> L
    GW -- "signed X-Portal-* headers" --> B
    GW -- "X-Api-Key + user headers" --> C
    A & L & B & C -- "service token<br/>(client credentials)" --> Internal
    Identity -- "audit events" --> Internal
    Internal --> Store
    Internal --> Hub
    Hub -- "live notifications" --> Shell
    Host <--> Redis
```

## 2. Projects and what depends on what

The building blocks are packed as NuGet packages. A system needs three of them: `ServiceDefaults` (which brings
logging, tracing, caching, exceptions and security), `Audit` and `Notifications`. Arrows point from a project to
what it references.

```mermaid
flowchart TB
    subgraph Apps["Applications"]
        Identity["HostPortal.Identity"]
        Host["HostPortal.Host"]
        SA["SystemA.Api"]
        SB["SystemB.Legacy"]
        SC["SystemC.Api"]
        LR["LeaveRequests.Api"]
        AppHost["HostPortal.AppHost<br/>(runs the apps, references none)"]
    end

    subgraph Packages["Shared libraries (NuGet packages)"]
        SD["ServiceDefaults"]
        Audit["Audit"]
        Notif["Notifications"]
        Logging["Logging"]
        Tracing["Tracing"]
        Caching["Caching"]
        Exceptions["Exceptions"]
        Security["Security"]
        Common["Common"]
    end

    Identity --> SD & Audit
    Host --> SD & Audit & Notif
    SA & SB & SC & LR --> SD & Audit & Notif

    SD --> Logging & Tracing & Caching & Exceptions & Security
    Audit --> Common & Security & Tracing
    Notif --> Common & Security & Tracing
    Logging --> Common
    Exceptions --> Common
    Security --> Common
```

What each library gives a system:

| Library | What it adds |
| --- | --- |
| `Common` | `Result` and `Error`, paging, shared contracts (`AuditEvent`, `PortalNotification`), header and claim names, `IUserContext`. |
| `Logging` | Serilog with the system name, correlation id and user on every line; `X-Correlation-Id` in and out. |
| `Tracing` | OpenTelemetry traces, metrics and logs, exported over OTLP (the Aspire dashboard). |
| `Caching` | `HybridCache`: memory first, Redis second when configured; key and tag helpers. |
| `Exceptions` | One ProblemDetails shape for every error, with `code`, `traceId` and `correlationId`. |
| `Security` | JWT bearer for the portal, signed headers, API keys, the current user, service tokens. |
| `Audit` | `IAuditLogger`, an outbox in the system's own database and a dispatcher to the central store. |
| `Notifications` | `INotificationService` with in-app (SignalR through the host) and email channels. |
| `ServiceDefaults` | One call that adds the first six, health checks and resilient HttpClients. |

## 3. Signing in once (OIDC code flow with PKCE)

The host is the OIDC client (`host-portal`). The browser never sees a token: they are stored next to the cookie
session, and `CookieTokenRefresher` refreshes the access token a minute before it expires.

```mermaid
sequenceDiagram
    autonumber
    actor U as User
    participant Br as Browser
    participant H as Host portal
    participant Id as Identity server

    U->>Br: open https://portal/
    Br->>H: GET / (no cookie)
    H-->>Br: 302 to /connect/authorize<br/>code, PKCE challenge, state, nonce
    Br->>Id: GET /connect/authorize
    Id-->>Br: 302 to /Account/Login
    U->>Br: user name and password
    Br->>Id: POST /Account/Login
    Id->>Id: check password, write audit "user.sign_in"
    Id-->>Br: 302 back to /connect/authorize, then to the host
    Br->>H: POST /signin-oidc (code, form_post)
    H->>Id: POST /connect/token<br/>code + PKCE verifier + client secret
    Id-->>H: access token (aud=host-portal), refresh token, id token
    H->>H: store tokens in the cookie session
    H-->>Br: Set-Cookie (HTTP-only), 302 to /
    Note over H,Id: Later, on any request: if the access token<br/>expires within a minute, the host uses the refresh token.<br/>If that fails, the session ends and the user signs in again.
```

Step 6 can be a directory password or a trip to an outside provider; section 12 shows both.

Files: `src/Host/HostPortal.Host/Auth/AuthenticationSetup.cs`, `Auth/CookieTokenRefresher.cs`,
`src/Identity/HostPortal.Identity/Endpoints/ConnectEndpoints.cs`, `Pages/Account/Login.cshtml.cs`,
`Data/ClientSeeder.cs` (clients, scopes and API resources from configuration).

## 4. Opening the shell and the menu

```mermaid
sequenceDiagram
    autonumber
    participant Br as Shell (src/Frontend/apps/shell)
    participant H as Host portal
    participant Cache as HybridCache
    participant Hub as SignalR hub

    Br->>H: GET /api/session (anonymous)
    alt not signed in
        H-->>Br: signedIn false
        Note over Br: go to /account/login?returnUrl=/#/{system}/{path}
    end
    Br->>H: GET /api/manifest
    H->>Cache: this user's menu
    alt not cached
        H->>H: systems from configuration with the admin's changes (SystemRegistry),<br/>keep the switched-on ones whose RequiredRole the user has
        H->>Cache: store, tagged with the user (signing out clears it)<br/>and with portal-systems (an admin change clears it)
    end
    H-->>Br: user, and systems: id, name, icon, basePath /systems/{id},<br/>frontend { type, remoteEntryUrl, remoteName, exposedModule }
    Br->>Hub: connect /hubs/notifications (cookie), once the manifest is in
    Note over Br: clicking a menu item sets #/{id}/{path}; the shell mounts<br/>the system's module or shows it in an iframe (section 10)
```

The menu is built from `Portal:Systems` in `src/Host/HostPortal.Host/appsettings.json`. Adding a system there adds
it to the menu and to the gateway, with no code change. An admin can then rename it, move it, change its role or
switch it off (section 13); the menu is ordered by the admin's position, then by name.

## 5. A request through the gateway

Every call from a system's page goes to `/systems/{id}/…` on the portal. This is the order the host handles it in
(`Program.cs`, `Gateway/GatewaySetup.cs`):

```mermaid
flowchart TD
    Req["Browser: GET or POST /systems/{id}/api/..."] --> Corr["Correlation id<br/>read X-Correlation-Id or create one"]
    Corr --> Log["Request logging"]
    Log --> Exc["Exception handler<br/>any error becomes ProblemDetails"]
    Exc --> Auth["Cookie authentication<br/>refresh the token if it is about to expire"]
    Auth -->|no session| R401["401 for API calls<br/>sign-in redirect for pages"]
    Auth --> Role{"Route policy system:{id}<br/>switched on, and user has RequiredRole?<br/>(SystemAccessHandler)"}
    Role -->|no| R403["403"]
    Role -->|yes| Csrf{"POST, PUT, PATCH or DELETE<br/>without X-CSRF header?"}
    Csrf -->|yes, and the system requires it| R403b["403"]
    Csrf -->|no| Strip["Remove what a browser could fake:<br/>portal cookies, Authorization,<br/>X-Portal-*, X-Api-Key"]
    Strip --> Fwd["Set X-Forwarded-Prefix /systems/{id},<br/>X-Portal-System, X-Correlation-Id"]
    Fwd --> Mode{"AuthMode of the system"}
    Mode -->|BearerToken| Bearer["Exchange the portal token<br/>for one with aud = the system<br/>(cached about 4 minutes)"]
    Mode -->|TrustedHeaders| Signed["Add user id, name, email, roles,<br/>timestamp and HMAC-SHA256 signature"]
    Mode -->|ApiKey| Key["Add X-Api-Key and<br/>user id, name, email, roles"]
    Bearer & Signed & Key --> Send["Remove /systems/{id} from the path<br/>and send to the system's Destination"]
    Send --> Sys["System handles the request"]
    Sys --> Resp["Response goes back unchanged,<br/>with X-Correlation-Id"]
```

## 6. How each kind of system signs the user in

### BearerToken: System A and Leave requests

The system only ever sees a short-lived token made for it. The portal token is refused (wrong audience).

```mermaid
sequenceDiagram
    autonumber
    participant H as Host gateway
    participant T as SystemTokenService
    participant Id as Identity server
    participant S as System (JWT bearer)

    H->>T: token for system X, this user
    alt cached for this user and portal token
        T-->>H: cached token
    else
        T->>Id: POST /connect/token<br/>grant_type=token-exchange<br/>subject_token=portal token<br/>audience=system-x, scope=system-x.api
        Id->>Id: is the subject token valid?<br/>may host-portal ask for this audience?
        Id-->>T: access token, aud=system-x, about 5 minutes
        T-->>H: token (cached in memory, never in Redis)
    end
    H->>S: request + Authorization: Bearer token
    S->>Id: signing keys (once, then cached)
    S->>S: check issuer, audience, expiry,<br/>role and scope policy
    S-->>H: 200, or 401 / 403 as ProblemDetails
```

The audiences and scopes that can be requested come from `Clients:ApiResources` in the identity server's
`appsettings.json`, so a new system needs no code change there either.

### TrustedHeaders: System B (legacy)

```mermaid
sequenceDiagram
    autonumber
    participant H as Host gateway
    participant MW as GatewaySessionBridge
    participant Dir as Legacy account directory
    participant P as Razor page

    H->>MW: request + X-Portal-User-* headers<br/>+ X-Portal-Timestamp + X-Portal-Signature
    MW->>MW: verify the HMAC with the shared secret,<br/>the system id and the time window
    alt bad or old signature
        MW-->>H: 401
    else valid
        MW->>Dir: find the local account by email
        alt no local account
            MW-->>H: 403
        else found
            MW->>MW: sign in the system's own cookie,<br/>audit "legacy.session_bridged"
            MW->>P: continue as that local user
            P-->>H: page, with the system's own antiforgery token
        end
    end
```

Opened directly, without the portal, System B still shows its own login form.

### ApiKey: System C

```mermaid
sequenceDiagram
    autonumber
    participant H as Host gateway
    participant K as ApiKeyAuthenticationHandler
    participant E as Endpoint

    H->>K: request + X-Api-Key + X-Portal-User-*
    K->>K: hash the key and compare with ApiKeys config
    alt unknown key
        K-->>H: 401
    else known key that may act for users
        K->>K: identity = the user from the headers<br/>(the key itself has no user)
        K->>E: policy: sub claim and system-c-user role
        E-->>H: 200, or 403
    end
```

## 7. The demo system end to end: a leave request

`LeaveRequests.Api` is a normal business system added with only the README's "Adding a new system" steps. Bob asks
for leave, Alice approves, Bob is told. This one flow uses every shared library.

```mermaid
sequenceDiagram
    autonumber
    actor Bob
    actor Alice
    participant H as Host portal
    participant L as Leave requests
    participant DB as Leave database
    participant D as Audit dispatcher
    participant Hub as SignalR hub

    Bob->>H: POST /systems/leave-requests/api/requests
    H->>L: POST /api/requests + Bearer (aud=leave-requests)
    L->>L: validate: dates, type, reason, 30 days at most,<br/>no overlap, enough balance
    alt rule broken
        L-->>H: 400 LEAVE.INVALID or 409 LEAVE.OVERLAPS /<br/>LEAVE.NOT_ENOUGH_BALANCE (ProblemDetails)
    else ok
        L->>DB: save request + audit "leave.submitted"<br/>in the same transaction (outbox)
        L->>L: clear the cached approver summary (tag)
        L->>H: POST /internal/notifications (service token)
        H->>Hub: "Leave request sent" to Bob
        L-->>H: 201 with the request
    end

    Alice->>H: GET /systems/leave-requests/api/approvals/pending
    H->>L: Bearer token with Alice's roles
    L-->>H: Bob's request (only approvers may list)
    Alice->>H: POST .../api/approvals/{id}/approve
    H->>L: approve
    L->>L: still pending? not her own request?
    L->>DB: status Approved + audit "leave.approved"
    L->>H: POST /internal/notifications
    H->>Hub: "Leave request approved" to Bob
    Hub-->>Bob: the bell shows it live
    L->>L: email channel: SMTP, or a log line when none is set
    L-->>H: 200

    loop every few seconds
        D->>DB: read audit events not sent yet
        D->>H: POST /internal/audit/events (service token)
        H->>H: store once per event id, only if the<br/>source system matches the calling client
        D->>DB: mark sent, or retry later with backoff
    end
```

The states a leave request goes through:

```mermaid
stateDiagram-v2
    [*] --> Pending: employee submits
    Pending --> Approved: approver approves
    Pending --> Rejected: approver rejects with a note
    Pending --> Cancelled: employee cancels
    Approved --> [*]
    Rejected --> [*]
    Cancelled --> [*]
```

Rules, all returned as ProblemDetails with a code:

| Rule | Answer |
| --- | --- |
| Missing or wrong fields | 400 `LEAVE.INVALID`, with an error per field |
| Dates overlap another pending or approved request | 409 `LEAVE.OVERLAPS` |
| More working days than are left this year (21 a year) | 409 `LEAVE.NOT_ENOUGH_BALANCE` |
| Approve, reject or cancel something no longer pending | 409 `LEAVE.NOT_PENDING` |
| Approver deciding their own request | 403 `LEAVE.SELF_APPROVAL` |
| Cancelling someone else's request | 403 `LEAVE.NOT_YOURS` |
| Unknown request | 404 `LEAVE.NOT_FOUND` |

Files: `src/Systems/LeaveRequests.Api/Application/LeaveService.cs` (rules), `LeaveEndpoints.cs` (API,
notifications, cache), `Program.cs` (the five onboarding steps), and the user interface in `src/Frontend/apps/leave-requests`, built
into `wwwroot/` and mounted by the shell as a federated module (section 10).

## 8. The shared libraries at work

### The pipeline every app starts with

`UsePortalDefaults()` puts the same three steps at the front of every app, so every request gets a correlation
id, a log line and one error format.

```mermaid
flowchart LR
    In["Request"] --> C["UsePortalCorrelation<br/>X-Correlation-Id"]
    C --> RL["UsePortalRequestLogging<br/>one line per request"]
    RL --> EX["UsePortalExceptions<br/>errors to ProblemDetails"]
    EX --> AU["Authentication and<br/>authorization"]
    AU --> UC["UsePortalUserLogContext<br/>user id on every log line"]
    UC --> EP["Endpoint"]
```

### Logs and traces: following one click across apps

The correlation id goes from the browser's request through the gateway to the system and on to every call the
system makes (audit, notifications), because a handler adds it to every outgoing `HttpClient` call. OpenTelemetry
carries the trace the same way, so the Aspire dashboard shows one trace across all apps.

```mermaid
flowchart LR
    B["Browser"] -->|"no id"| H["Host<br/>creates id abc123<br/>logs: host-portal abc123"]
    H -->|"X-Correlation-Id: abc123<br/>traceparent"| S["System<br/>logs: leave-requests abc123"]
    S -->|"X-Correlation-Id: abc123<br/>traceparent"| I["Host /internal/notifications<br/>logs: host-portal abc123"]
    H & S & I -.->|"OTLP: traces, metrics, logs"| Dash["Aspire dashboard"]
    H -->|"response header<br/>X-Correlation-Id: abc123"| B
```

### Errors: one shape everywhere

```mermaid
flowchart TD
    Code["Endpoint code"] --> R{"Returns a Result?"}
    R -->|"Result failure:<br/>Error with code and type"| TH["ToHttpResult()"]
    R -->|"throws"| T{"Exception type"}
    T -->|PortalException| PH["PortalExceptionHandler"]
    T -->|BadHttpRequestException| PH
    T -->|anything else| PH
    TH --> PD["ProblemDetails<br/>status, title, code, errors,<br/>traceId, correlationId"]
    PH --> PD
    PD --> Map["Validation 400, NotFound 404,<br/>Conflict 409, Unauthorized 401,<br/>Forbidden 403, otherwise 500<br/>with PORTAL.UNEXPECTED and no internals"]
```

### Audit: never lost, never counted twice

```mermaid
flowchart LR
    W["IAuditLogger.Write(...)"] --> OB[("Outbox table<br/>in the system's own database")]
    Biz["Business change"] --> OB
    OB -->|"same SaveChanges,<br/>same transaction"| OB
    OB --> Disp["AuditOutboxDispatcher<br/>background service"]
    Disp -->|"batch + service token"| Ingest["Host /internal/audit/events"]
    Ingest --> Check{"source system =<br/>calling client?"}
    Check -->|no| Ref["403"]
    Check -->|yes| Central[("Central audit store<br/>one row per event id")]
    Disp -->|"failed: retry after<br/>5s, 10s, 20s ... up to 10 min"| OB
    Central --> Q["GET /api/audit<br/>portal-admin only"]
```

### Notifications

```mermaid
flowchart LR
    Svc["INotificationService.SendAsync<br/>(recipient, title, message, channels)"] --> InApp & Email
    InApp["In-app channel"] -->|"in a system:<br/>POST /internal/notifications"| HostHub["Host SignalR hub"]
    InApp -->|"in the host:<br/>straight to the hub"| HostHub
    HostHub -->|"to the user's own connection<br/>(by user id)"| Bell["Shell bell and toast"]
    Email["Email channel"] -->|"Notifications:Email:SmtpHost set"| SMTP["SMTP server"]
    Email -->|"not set"| LogLine["Log line: Email not sent"]
```

A channel that fails is logged and does not stop the others.

### Caching

```mermaid
flowchart LR
    Get["cache.GetOrCreateAsync(key, factory, tags)"] --> L1{"In this process's memory?"}
    L1 -->|yes| Done["value"]
    L1 -->|no| L2{"In Redis?<br/>(only when configured)"}
    L2 -->|yes| Done
    L2 -->|no| F["run factory once,<br/>even with many callers"] --> Save["store in memory and Redis"] --> Done
    Change["A change, e.g. a new leave request"] --> Tag["RemoveByTagAsync(tag)"] --> Gone["entries with that tag are dropped"]
```

Keys are built with `CacheKeys.For(system, area, parts...)` so systems never collide, and tags with
`CacheTags.System(id)`. Exchanged tokens are the one thing cached in memory only, never in Redis.

## 9. Running it: Aspire and ports

`dotnet run --project src/AppHost/HostPortal.AppHost` starts everything and passes each app the addresses of the
others.

```mermaid
flowchart TB
    AH["HostPortal.AppHost<br/>dashboard :17000"] --> Redis[("redis")]
    AH --> Id["identity :7001"]
    AH --> Host["host :7000"]
    AH --> A["system-a :7101"]
    AH --> B["system-b :7102"]
    AH --> C["system-c :7103"]
    AH --> L["leave-requests :7104"]
    Host -. "Portal__Systems__*__Destination" .-> A & B & C & L
    A & B & C & L & Host -. "Identity__Authority,<br/>ServiceClient__Authority" .-> Id
    A & B & C & L -. "Audit__CentralStoreUrl,<br/>Notifications__HostUrl" .-> Host
    Id -. "Audit__CentralStoreUrl" .-> Host
    Host & A & B & C & L -. "ConnectionStrings__redis" .-> Redis
```

## 10. Micro-frontends: modules and the iframe bridge

The shell is a small Vue 3 app (`src/Frontend/apps/shell`) that owns the fixed frame: the top bar, the menu, the
bell, the toasts and the theme. Each system's user interface is loaded into that frame in one of two ways, chosen
per system by `Portal:Systems:{id}:Frontend` in the host's configuration and sent to the shell in the manifest.

| `Frontend:Type` | How it is shown | Used by |
| --- | --- | --- |
| `Federated` | The shell loads the system's `remoteEntry.js` with Module Federation at run time and calls its `mount(element, context)`. The module renders in a shadow root inside the frame and shares the shell's Vue. | Leave requests |
| `Iframe` (default) | The shell shows `/systems/{id}/{path}` in an iframe. If the page loads `/portal-bridge/v1.js`, it talks to the shell through the bridge below; if not, it still works as a plain iframe. | System B (with the bridge), Systems A and C |

Both kinds live on the portal's own origin, behind the gateway, so the cookie, CSRF and content security policy
rules from the earlier sections apply unchanged. Nothing about a system's front end is compiled into the shell:
adding a federated system is configuration only.

```mermaid
flowchart LR
    subgraph Shell["Shell (host wwwroot)"]
        Frame["Fixed frame<br/>App.vue, TopBar, SideMenu, ToastList"]
        Loader["remotes.ts<br/>registerRemotes + loadRemote"]
        Framed["FramedSystem.vue<br/>createFrameBridge"]
    end
    Manifest["/api/manifest<br/>frontend per system"]
    subgraph LR["/systems/leave-requests/ (gateway)"]
        Remote["remoteEntry.js<br/>exposes ./mount"]
    end
    subgraph SB["/systems/system-b/ (gateway)"]
        Page["Legacy page<br/>+ /portal-bridge/v1.js"]
    end
    Manifest --> Frame
    Frame -- "type Federated" --> Loader --> Remote
    Frame -- "type Iframe" --> Framed -- "postMessage" --> Page
```

### The module contract

A federated system exposes one module, `./mount` by default, whose default export (or `mount` export) is:

```ts
mount(element: HTMLElement, context: PortalRemoteContext): () => void   // returns unmount
```

`context` (`src/Frontend/packages/portal-sdk/src/types.ts`) gives the module the user, the theme, its `basePath`
(`/systems/{id}`, for its API calls through the gateway) and its current `path`, and lets it `navigate` (inside
itself or to another system), `reportPath` when its own tabs change, `notify` (a toast), and subscribe to theme and
path changes. The contract does not depend on Vue; a module built with any framework can implement it.

The shell keeps the module's path in the address (`#/leave-requests/approvals`), so back, forward, refresh and
links into a system's page all work. Vue is shared as a singleton, so a Vue module does not download its own copy. If a module fails to load, the shell shows a banner with a link to the system's own page.

`PortalOptionsValidator` refuses to start the host if a federated system's `RemoteEntry` is not a relative path
under the system (no `//`, `..` or backslash), its `RemoteName` is not a plain identifier, or its `ExposedModule`
does not start with `./`. The manifest turns `RemoteEntry` into `/systems/{id}{RemoteEntry}`, so a module can only
be loaded from behind the gateway.

### The iframe bridge

The bridge (`host-portal.bridge`, version 1) is a small `postMessage` protocol for systems that stay in an iframe.
Every message is `{ protocol, version, type, payload }`. Each side accepts a message only from the other side's
window and the portal's origin, and parses it against a strict schema: paths must be safe sub-paths, and theme
values must be `--portal-*` custom properties without `url(`, `;` or braces. Anything else is ignored.

```mermaid
sequenceDiagram
    autonumber
    participant S as Shell (FramedSystem.vue)
    participant F as System page in the iframe
    F->>S: ready
    S->>F: context { systemId, basePath, path, user, theme }
    F->>S: resize { height }  (ResizeObserver)
    F->>S: navigated { path, title }  (on every page load)
    Note over S: the address becomes #/{system}/{path}
    F->>S: notify { title, message, severity }
    Note over S: a toast in the shell
    F->>S: navigate { systemId?: "leave-requests", path }
    Note over S: opens another system, if it is in the user's menu
    S->>F: theme { name, tokens }  (when the user switches)
    S->>F: navigate { path }  (back or forward)
```

| Shell to system | Payload |
| --- | --- |
| `context` | `systemId`, `basePath`, `path`, `user`, `theme`, sent in answer to `ready` |
| `theme` | `name` and `tokens` (`--portal-*` custom properties) |
| `navigate` | `path` inside the system |

| System to shell | Payload |
| --- | --- |
| `ready` | none |
| `navigated` | `path` relative to the system, optional `title` |
| `navigate` | `path`, and `systemId` to open another system |
| `resize` | `height` in pixels |
| `notify` | `title`, `message`, `severity` (`info`, `success`, `warning`, `error`) |

A legacy page joins with one script tag; System B's `Pages/_Layout.cshtml` adds it only when it is opened through
the gateway (`PathBase` is set), so its own login form still works on its own:

```html
<script src="/portal-bridge/v1.js" defer></script>
<script>
  // optional: the connection is created automatically
  document.addEventListener("DOMContentLoaded", () => PortalBridge.getConnection()?.notify({ title: "System B", message: "Saved", severity: "success" }));
</script>
```

The script applies the theme as `--portal-*` variables, reports the page's path and height, and turns a
`navigate` message from the shell into a page load. A page that uses `--portal-*` variables in its CSS follows the
portal's light and dark themes.

### Reading the front-end code (Vue)

The front ends are written in [Vue 3](https://vuejs.org/guide/introduction.html) with TypeScript, built by Vite.
Every screen is a single-file component (`.vue`): a `<script setup lang="ts">` block with the component's data and
functions, and a `<template>` block with its HTML. The shell's styles are in `app.css`; the Leave requests module's
are in `styles.css`, which `mount.ts` puts inside the module's shadow root (so the components have no `<style>` blocks).

```text
src/Frontend/
  packages/portal-sdk/src/      plain TypeScript, no Vue: types, theme, hash routes, the module contract, the iframe bridge
  apps/shell/src/
    main.ts                     createApp(App).mount("#root"): the start of the shell
    App.vue                     signs in, loads /api/manifest, holds the state, picks what the content area shows
    api.ts                      fetch with the X-CSRF header; a 401 sends the browser to sign in
    router.ts                   useHashRoute(): the #/system/path in the address bar, as a reactive value
    theme.ts                    useTheme(): light or dark, saved in localStorage
    notifications.ts            useLiveNotifications(): the SignalR connection to /hubs/notifications
    remotes.ts                  loads a federated module at run time (Module Federation)
    components/
      TopBar.vue, SideMenu.vue, ToastList.vue, WelcomePage.vue   the fixed frame
      SystemView.vue            picks FederatedSystem.vue (a module) or FramedSystem.vue (an iframe)
      admin/                    AdminPage.vue with its tabs: SystemsAdmin, SystemEditor, PeopleAdmin, AccountPanel, ActivityAdmin
  apps/leave-requests/src/
    mount.ts                    the module's one export: makes a shadow root and runs createApp(App, { context }) in it
    standalone.ts               the same UI as a page of its own (index.html), when the system is opened directly
    App.vue, MyRequests.vue, ApprovalsList.vue   the screens
  apps/*/test/                  unit tests (Vitest and @vue/test-utils)
  e2e/                          browser tests (Playwright) against the running portal
```

The Vue ideas the code uses, each with one place to see it:

| Idea | What it does | Example |
| --- | --- | --- |
| `ref()` | A value the template follows: change `x.value` and the screen updates. | `unread` and `toasts` in `App.vue` |
| `reactive()` | The same for an object whose fields change one by one. | the form in `SystemEditor.vue` |
| `shallowRef()` | Follows only replacing the whole value, so the object inside stays plain. Used for data that is posted to iframes. | `manifest` in `App.vue` |
| `computed()` | A value worked out from others, recalculated only when they change. | `system`, `showAdmin` in `App.vue` |
| `watch()` | Runs code when a value changes (`immediate: true` also runs it at once). | loading a page of people in `PeopleAdmin.vue` |
| `defineProps` / `defineEmits` | Data goes down to a child as props; the child tells its parent what happened with events (`emit("saved", system)`, heard as `@saved`). | `SystemEditor.vue` |
| `v-if`, `v-for`, `v-model` | Show something only when true, repeat it per item, and bind an input to a value both ways. | `TopBar.vue`, `ActivityAdmin.vue` |
| `:key` | A new key makes Vue build a fresh component instead of reusing the old one. | `SystemView` and `AccountPanel` |
| `onMounted` / `onBeforeUnmount` | Run code once the component is on the page, and clean up before it goes. | `FramedSystem.vue` starts and stops the bridge |
| Composables | A function named `useSomething()` that bundles state and its lifecycle so components can share it. | `useHashRoute`, `useTheme`, `useLiveNotifications` |
| Custom directive | Code attached to an element, written `v-name`. | `v-focus` in `ApprovalsList.vue` |

Data flows one way: `App.vue` owns the manifest, the route, the theme, the notifications and the toasts, passes
them down as props, and changes them when a child emits an event. A federated module is a separate Vue app with its
own state; it talks to the shell only through the `context` it gets in `mount`.

To add a screen to the shell: make a `.vue` file under `components/`, import it in the component that shows it, and
give it props for what it needs and events for what it changes. `npm run typecheck` (vue-tsc) checks the templates
too, so a misspelled prop or a wrong type is caught before the build.

### Front-end source and build

| Path | What it is |
| --- | --- |
| `src/Frontend/packages/portal-sdk` | Types, theme tokens, the module contract and both ends of the bridge. Also built into `portal-bridge.js`, which the shell build copies to `/portal-bridge/v1.js`. |
| `src/Frontend/apps/shell` | The shell. Builds into `src/Host/HostPortal.Host/wwwroot`. |
| `src/Frontend/apps/leave-requests` | The Leave requests module. Builds into `src/Systems/LeaveRequests.Api/wwwroot` (`remoteEntry.js`, plus an `index.html` that runs it on its own when the system is opened directly). |
| `src/Frontend/e2e` | Playwright tests against the running portal. |

The host serves `/assets/*` with a one-year immutable cache (file names carry a hash) and everything else, including
`index.html` and `remoteEntry.js`, with `no-cache`, so a new build is picked up at once. The shell's pages get a
content security policy that allows scripts, frames and connections only from the portal's own origin
(`ShellHosting.cs`); `/systems/*` keeps whatever the system sends.

## 11. Production setup: containers, databases and keys

`compose.yaml` runs the same apps as Aspire, but the way production would: each app in a container built from
`deploy/Dockerfile`, HTTPS everywhere, PostgreSQL and Redis, and every setting and secret from the environment
(`.env`, written by `deploy/new-env.sh`). Nothing in the code changes between the two; only configuration does.

```mermaid
flowchart LR
    Browser(["Browser"]) -- "https://portal.localhost:7000" --> Host
    Browser -- "https://identity.localhost:7001" --> Id
    subgraph net["network portal (172.30.0.0/24)"]
        Certs["certs<br/>(runs once)"] -. "server, signing, encryption,<br/>data protection certificates" .-> Vol[("certs volume")]
        Host["host<br/>alias portal.localhost"] -- "https" --> A["system-a"] & B["system-b"] & C["system-c"] & L["leave-requests"]
        Host & A & B & L & Id -- "Npgsql" --> PG[("postgres<br/>identity, portal, orders,<br/>legacy, leave, system_c")]
        C -- "audit outbox" --> PG
        Host & A & B & C & L & Id --> R[("redis")]
        Id["identity<br/>alias identity.localhost"]
        B --> Keys[("system-b-keys volume")]
    end
    Vol -. "read-only" .-> Host & Id & A & B & C & L
```

**One address for the identity server.** Browsers resolve every `*.localhost` name to the machine itself, so
`https://identity.localhost:7001` reaches the published port. Inside the network the same name is an alias of the
identity container, which listens on the same port. The issuer in tokens is therefore the same for the browser, the
host and the systems, and token validation needs no special cases.

**Certificates.** The `certs` service (`tools/HostPortal.DevCertificates`) runs before every app. On the first run
it creates a private CA, a server certificate for all the names above, the identity server's signing and encryption
certificates, and the certificate that encrypts cookie keys. Later runs keep them and only reissue the server
certificate when the names change. `ca-bundle.crt` (the system roots plus the private CA) is each app's
`SSL_CERT_FILE`, so the apps trust each other over HTTPS. The CA's own key stays readable by the tool only. In a
real deployment these files come from your own PKI instead, through the same settings.

**Databases.** `HostPortal.Data` (`DatabaseExtensions.cs`) registers each app's `DbContext` on the engine that
`Database:Provider` names. Before the app takes requests, a hosted service brings the schema up to date: on
PostgreSQL the identity server and the host apply their EF Core migrations (`Data/Migrations`,
`AuditStore/Migrations`); the demo systems and SQLite files are created if missing. Each app gets its own database.

**Keys that survive restarts.** Cookies and antiforgery tokens are protected by ASP.NET Core data protection keys.
`DataProtectionExtensions.cs` stores them in the app's own PostgreSQL database (the host and the identity server), or
in `DataProtection:KeysPath` on a volume (System B, which has no database of its own here), and encrypts them with
the data protection certificate. Outside Development an app refuses to start if its keys would be lost on restart or
stored unencrypted. So a restart, or a second instance, keeps everybody signed in. The identity server's token keys
are the signing and encryption certificates, so issued tokens also stay valid.

**HTTPS and proxies.** Each app's Kestrel reads its certificate from `Kestrel:Certificates:Default`, and outside
Development the host and the identity server send HSTS. The systems trust `X-Forwarded-*` headers only from
`Gateway:KnownNetworks`, the gateway's network.

| File | What it is |
| --- | --- |
| `deploy/Dockerfile` | Builds the front ends, publishes one app (`PROJECT`, `ASSEMBLY`) and runs it as a non-root user |
| `compose.yaml` | The whole portal, its settings and volumes |
| `deploy/new-env.sh` | Writes `.env` with random secrets |
| `deploy/postgres/init.sql` | Creates one database per app |
| `deploy/settings/identity.json` | The identity server's container settings: directory, partner provider, demo users |
| `deploy/ldap/directory.ldif` | The demo directory's people and groups |
| `tools/HostPortal.DevCertificates` | Makes the local CA and certificates |
| `src/BuildingBlocks/HostPortal.Data` | Engine choice, migrations on start, data protection key storage |

## 12. Company sign-in: the directory, outside providers and linked accounts

The identity server keeps one **portal account** per person (`portal_accounts`) and the **sign-ins** linked to it
(`account_logins`, keyed by source and the source's own id for the person). Every source ends in the same place,
`AccountService`: an `ExternalIdentity` (who the source says this is, with roles already mapped) comes in, and a
portal account comes out, or the answer that the person has to link one first. The account id is the `sub` the
portal and every system see.

```mermaid
flowchart LR
    subgraph sources["Sign-in sources"]
        D["Company directory<br/>(AD / LDAP)"]
        P["Outside OIDC provider"]
        U["Demo users<br/>(configuration)"]
    end
    D -- "LdapDirectory: find, bind,<br/>groups → roles" --> S["AccountService"]
    U -- "ConfiguredUserSource" --> S
    P -- "OpenIddict client: code + PKCE,<br/>token validation, claims → roles" --> S
    S -- "linked sign-in found" --> A[("portal_accounts<br/>account_logins")]
    S -- "first time" --> L["/account/link<br/>link by password, or new account"]
    L --> A
    A -- "sub = account id,<br/>roles = all sign-ins' roles<br/>+ roles an admin gave" --> T["Session cookie →<br/>/connect/authorize → tokens"]
```

**A directory sign-in** (`Users/Ldap/LdapDirectory.cs`): the service account searches `BaseDn` with `UserFilter`
(the typed name escaped by `LdapFilter.Escape`); exactly one entry must match. A second connection binds as that
entry with the typed password, which is the password check. Groups come from `GroupsAttribute` or a group search,
and `LdapSignInSource.RolesFor` maps them to roles. A network or TLS failure is reported as "directory unavailable".
`PasswordSignIn` asks the directory first, then the demo users, and refuses an empty password up front.

**An outside provider** (`Endpoints/ExternalSignInEndpoints.cs`):

```mermaid
sequenceDiagram
    autonumber
    actor U as Person
    participant Br as Browser
    participant Id as Identity server
    participant P as Outside provider

    Br->>Id: POST /account/login?handler=External (provider=partners)
    Id-->>Br: 302 to the provider's authorize endpoint (code, PKCE, state)
    U->>P: signs in there
    P-->>Br: back to /callback/login/partners with a code
    Br->>Id: GET /callback/login/partners
    Id->>P: POST token endpoint (code, verifier, client secret), then user info
    Id->>Id: validate the id token, map claims to roles
    alt this sign-in is linked
        Id->>Id: refresh roles, session cookie, audit user.sign_in
        Id-->>Br: 302 back to /connect/authorize, then to the portal
    else first time
        Id->>Id: hold the identity in a 10-minute cookie
        Id-->>Br: 302 to /account/link
        U->>Id: sign in to an existing account, or "Continue as a new user"
        Id->>Id: link or create, audit account.linked / account.created
        Id-->>Br: 302 back to /connect/authorize, then to the portal
    end
```

**Rules that keep accounts safe.** A sign-in is linked to one account only. Linking needs proof of both sides: the
person is signed in to the account (or signs in to it on the link page) and has just signed in at the source. The
only automatic link is `AutoLinkByVerifiedEmail`, for a provider the administrator trusts, and only to exactly one
active account. Roles from a source are replaced at each sign-in with that source, so removing someone from a
directory group takes the role away the next time they sign in. Roles an admin gives (section 13) are kept apart and stay until an admin takes them away. A switched-off account
(`IsActive`) cannot sign in, and its refresh tokens and token exchanges stop working. The last sign-in cannot be removed.

**Wrong passwords** (`Users/SignInLimits.cs`). Every password form (login, link, linking the directory) goes
through two limits. Rate limiting allows each client address `PerClientPermitLimit` posts a minute and answers
`429` after that. `SignInLockout` counts wrong passwords per user name in the distributed cache (Redis), so all
instances share the lock:

```mermaid
flowchart TD
    F["POST password form"] --> R{"Address over<br/>30 posts a minute?"}
    R -- yes --> X["429 Too Many Requests<br/>+ Retry-After"]
    R -- no --> K{"User name locked?"}
    K -- yes --> KL["'Too many wrong passwords'<br/>audit user.sign_in (failure)<br/>directory not asked"]
    K -- no --> C["PasswordSignIn:<br/>directory, then demo users"]
    C -- right --> OK["Clear the count, sign in"]
    C -- "directory down" --> DOWN["'Can't be reached'<br/>not counted"]
    C -- wrong --> W["Count + 1<br/>(15-minute window)"]
    W -- "5th" --> L["Lock 15 minutes<br/>audit user.locked_out"]
    W -- "below 5" --> NR["'Not right'"]
```

**In the container run** the `ldap` service (OpenLDAP, LDAPS only, anonymous binds off, seeded from
`deploy/ldap/directory.ldif`) is the directory, and `partner-idp` (`tools/HostPortal.MockOidc`, alias
`idp.localhost`) is the outside provider. The `certs` service issues the directory's PEM certificate, with its key
readable by the directory's user only. The integration tests run the same provider in memory.

| File | What it is |
| --- | --- |
| `Users/Accounts.cs`, `Users/AccountService.cs` | Portal accounts, linked sign-ins, and the rules for signing in, linking and unlinking |
| `Users/PortalUserStore.cs` | Password sources (`PasswordSignIn`, demo users) and the user lookup for tokens |
| `Users/SignInLimits.cs` | The lock after too many wrong passwords and the per-address limit on password forms |
| `Users/Ldap/*` | Directory settings, the LDAP client and group-to-role mapping |
| `Users/External/ExternalSignInOptions.cs` | Outside providers' settings and claim-to-role mapping |
| `Endpoints/ExternalSignInEndpoints.cs` | The provider callback and the shared session helpers |
| `Pages/Account/Login`, `Link`, `Links` | The login page, the first-time link page and the account page |
| `Data/Migrations/*_Accounts.cs` | The PostgreSQL tables |

## 13. Administration: systems, people and activity

People with the `portal-admin` role see **Administration** in the shell's menu (`#/admin/systems`, `#/admin/people`,
`#/admin/activity`). The pages are part of the shell (`components/admin/*`) and call the host's `/api/admin`, which
needs the admin role and, for changes, the `X-CSRF` header like the gateway.

```mermaid
flowchart LR
    Shell["Shell admin pages<br/>#/admin/…"] -- "cookie + X-CSRF" --> Api["Host /api/admin<br/>Endpoints/AdminEndpoints.cs<br/>policy portal-admin"]
    Api -- "systems" --> Reg["SystemAdminService → system_settings<br/>SystemRegistry (cached, tag portal-systems)"]
    Reg --> Menu["/api/manifest"]
    Reg --> Gw["Gateway policy system:{id}"]
    Api -- "accounts: exchange the admin's token<br/>for aud = identity-admin" --> IdApi["Identity /api/admin/accounts<br/>Endpoints/AdminEndpoints.cs<br/>role portal-admin + scope identity-admin.api"]
    IdApi --> Acc["AccountAdminService → account_role_grants,<br/>portal_accounts.IsActive, revoke tokens"]
    Api -- "activity" --> Audit["/api/audit → central audit store"]
    Reg & Acc -. "audit events" .-> Audit
```

**Systems.** `Portal:Systems` stays the source of where a system lives, how it signs people in and its secrets. An
admin can change only its name, description, icon, the role needed to open it (or none, for anyone signed in), its
place in the menu and whether it is switched on. `SystemAdminService` stores just the fields that differ from
configuration, one row per system in `system_settings`, and deletes the row when nothing differs (**Back to
configured** does that too). `SystemRegistry` merges configuration with those rows; settings for a system that is no
longer configured are ignored. It caches the rows in HybridCache under the tag `portal-systems`, which every change
clears, with a 30-second local copy, so other host instances see a change within that time. The gateway's route
policy `system:{id}` asks `SystemAccessHandler`, which reads the registry on each request, so a switched-off system
is refused at once. The admin view shows whether a secret is configured, never the secret. The id `admin` is
reserved for the admin pages, and role names are checked (`PortalRoles.IsValidName`) in configuration and in changes.

**People.** Accounts live in the identity server, so the host does not touch its database. For each call it
exchanges the admin's own portal token for a short-lived one with audience `identity-admin` and scope
`identity-admin.api` (`Systems/IdentityAdminClient.cs`), and forwards the call. The identity server validates that
token itself (OpenIddict validation, local server) and requires the `portal-admin` role in it, which the exchange
reads from the database, so an admin whose role was taken away is refused there once the exchanged token the host
holds (a few minutes) runs out, even with an older session. The host's own checks, including system changes, go by
the roles of the session, which follow an admin's changes as described below. The actor in
the audit events is the admin from the token. `AccountAdminService`:

- lists and finds accounts by name, user name or email, with paging;
- gives and takes away roles: they are kept in `account_role_grants`, apart from the roles each sign-in brings, so
  the directory can still add and remove its own roles at each sign-in; an account's roles are both together;
- switches an account off or on; switching off also revokes its tokens, so refresh and exchange stop at once and
  the open portal session ends when its access token runs out;
- removes a sign-in, but never the last one;
- refuses to let an admin switch off their own account or take away their own admin role (409), so the portal
  cannot be left without its admin by mistake.

**Changes reach open sessions.** The host's session is a cookie that holds the person's roles as they were when
they were read. After an admin changes an account (access or a removed sign-in), the host:

1. clears the person's cached menu and system tokens (cache tag `user:{id}`);
2. notes the time of the change for that person in the shared cache (`AccessChanges`, key
   `host-portal:access-changed:{id}`, kept 9 hours, longer than a session);
3. tells the person's open shells over SignalR (`access-changed`).

On every request with a session cookie, after the access token is kept fresh, `SessionAccessRefresher` compares that
time with the cookie's own note of when its roles were read (`hp.access_read_at`). When the change is newer, it reads
the person's name, email and roles again from the identity server's userinfo endpoint with the session's access
token, replaces them in the session and writes the cookie again. Userinfo refusing the token (a switched-off account,
whose tokens are revoked) ends the session there. If the identity server cannot be reached, the session keeps its
roles and tries again on the next request. `POST /api/session/refresh` (with the X-CSRF header) does the same at once
on whichever host instance answers, for the shell to call when it is told of a change, before it reads its menu again. The menu's cache key includes a hash
of the roles, so a session with new roles never gets a menu built for the old ones.

Whenever `CookieTokenRefresher` gets new tokens (a minute before the access token runs out), the session reads the
account from userinfo as well, whether or not a change was noted. Each host instance keeps the change time in memory
for at most 5 seconds, so on another instance a request can still see the old roles for that long. Without Redis each
instance has its own cache, and a session on another instance learns of the change at its next token refresh.

```mermaid
sequenceDiagram
    participant A as Admin's shell
    participant H as Host
    participant C as Shared cache
    participant I as Identity server
    participant P as Person's shell
    A->>H: PUT /api/admin/accounts/{id}/access
    H->>I: change the account
    H->>C: note "access changed now" for {id}
    H-->>P: SignalR access-changed
    P->>H: POST /api/session/refresh
    H->>I: userinfo with the session's token
    I-->>H: current name, email and roles (or 401)
    H-->>P: new cookie with the new roles (or signed out)
    P->>H: GET /api/manifest
```

**Activity** reads the central audit store (`/api/audit`), newest first, filtered by system, action or person.
Changes are audit events too: `system.settings_changed` (only the fields that changed), `system.settings_reset`,
`account.access_changed` (active, roles added and removed) and `account.unlinked`, each with the admin as actor.

| File | What it is |
| --- | --- |
| Host `Systems/SystemRegistry.cs` | Configuration merged with the admin's changes, cached, and who may open each system |
| Host `Systems/SystemAdmin.cs` | Rules for changes, storing only what differs, reset, the roles to offer, audit |
| Host `Systems/SystemAccess.cs` | The gateway's per-system access check |
| Host `Systems/IdentityAdminClient.cs` | Exchanges the admin's token and forwards account calls to the identity server |
| Host `Endpoints/AdminEndpoints.cs` | `/api/admin`: systems, roles and accounts |
| Host `Auth/SessionAccess.cs` | When an account's access changed, and bringing open sessions up to date |
| Identity `Users/AccountAdmin.cs` | Finding accounts, roles an admin gives, switching off, the self-lockout guard |
| Identity `Endpoints/AdminEndpoints.cs` | `/api/admin/accounts` and its policy |
| Shell `components/admin/*` | The Systems, People and Activity pages |
| `*_SystemSettings.cs`, `*_AccountRoleGrants.cs` | The PostgreSQL tables |
