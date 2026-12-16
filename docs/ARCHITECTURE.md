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

---

## 1. The big picture

The browser only ever talks to the host portal, on one origin. The host keeps the user's tokens on the server
(backend for frontend), shows the shell, and forwards `/systems/{id}/…` to each system through the YARP gateway,
signing the user in the way that system understands. Systems call back to the host with their own service token
to store audit events and push notifications.

```mermaid
flowchart LR
    subgraph Browser
        Shell["Shell page<br/>menu, bell, iframe"]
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

Files: `src/Host/HostPortal.Host/Auth/AuthenticationSetup.cs`, `Auth/CookieTokenRefresher.cs`,
`src/Identity/HostPortal.Identity/Endpoints/ConnectEndpoints.cs`, `Pages/Account/Login.cshtml.cs`,
`Data/ClientSeeder.cs` (clients, scopes and API resources from configuration).

## 4. Opening the shell and the menu

```mermaid
sequenceDiagram
    autonumber
    participant Br as Shell (app.js)
    participant H as Host portal
    participant Cache as HybridCache
    participant Hub as SignalR hub

    Br->>H: GET /api/me
    H-->>Br: id, name, roles
    Br->>H: GET /api/manifest
    H->>Cache: this user's menu
    alt not cached
        H->>H: keep the systems whose RequiredRole the user has
        H->>Cache: store, tagged with the user (signing out clears it)
    end
    H-->>Br: systems: id, name, icon, url /systems/{id}/
    Br->>Hub: connect /hubs/notifications (cookie)
    Note over Br: clicking a menu item loads /systems/{id}/<br/>in the iframe, on the portal's own origin
```

The menu is built from `Portal:Systems` in `src/Host/HostPortal.Host/appsettings.json`. Adding a system there adds
it to the menu and to the gateway, with no code change.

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
    Auth --> Role{"Route policy system:{id}<br/>user has RequiredRole?"}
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
notifications, cache), `Program.cs` (the five onboarding steps), `wwwroot/` (the page shown in the shell).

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
