![WebExpress](https://raw.githubusercontent.com/webexpress-framework/.github/main/docs/assets/img/banner.png)

# User guide
Welcome to the `WebExpress.WebCore` User Guide. This guide will help you get started with `WebExpress.WebCore` and make the most out of its 
features. Follow the links below to begin your journey.

# Getting started
To get started with `WebExpress.WebCore`, use the following guides:

- [Installation Guide](https://github.com/webexpress-framework/WebExpress/blob/main/docs/installation_guide.md) 
- [Development Guide](https://github.com/webexpress-framework/WebExpress/blob/main/docs/development_guide.md)
- [WebExpress.WebCore API Documentation](https://webexpress-framework.github.io/WebExpress.WebCore/) 
- [WebExpress.WebUI API Documentation](https://webexpress-framework.github.io/WebExpress.WebUI/) 
- [WebExpress.WebApp API Documentation](https://webexpress-framework.github.io/WebExpress.WebApp/) 
- [WebExpress.WebIndex API Documentation](https://webexpress-framework.github.io/WebExpress.WebIndex/) 

We hope you enjoy using `WebExpress.WebCore` and find it valuable for your projects. Happy coding!

## Access to endpoints
Access is denied unless it is granted. Every request to a page, REST API, resource or socket is checked against the policies of its endpoint:

- An endpoint without a policy requires a signed-in caller. It used to be served to anybody, so an endpoint that forgot its policy was public.
- `[Policy<PublicAccessPolicy>]` makes an endpoint public, for example a login page or the API it signs in through. A class implementing `IPublicEndpoint` is public as well; the interface is inherited, which a base class such as the login page of an application template needs, since attributes are read from the concrete class only.
- `[Policy<AuthenticatedAccessPolicy>]` requires a signed-in caller; any other policy requires a caller whose groups grant it.
- A policy that cannot be created denies access.
- Assets (scripts, styles, images of the framework and plugins) are public.

`WebExpress:Security:PublicByDefault` set to `true` serves endpoints without a policy to everybody again. It is meant only for migrating an application whose public endpoints are not yet marked.

## Privileged actions
Policies decide whether a caller may do something at all. Some actions are dangerous enough that holding the right is not enough: the caller has to confirm them, or prove again who they are, right before they run - deleting an account, rotating a key, changing who may administer the application. The browser holding the sign-in may no longer be in the hands of the person who signed in, and a sign-in lasts for days. The elevation framework asks again at the moment that matters, much as an operating system asks before a program changes the system.

### Declaring an action
A privileged action is a public sealed class implementing `IPrivilegedAction`, discovered for every application its plugin serves:

```csharp
[Name("myplugin:action.deleteuser.name")]
[Description("myplugin:action.deleteuser.description")]
[Assurance(ElevationAssurance.Credential)]   // what has to be proven; the default
[ElevationLifetime(300)]                     // how long a confirmation lasts, in seconds (default 300, at most 3600)
[SingleUse]                                  // spent on the first execution
public sealed class DeleteUserAction : IPrivilegedAction { }
```

|Assurance     |The caller ...                 |Protects against
|--------------|-------------------------------|--------------------------------------
|`Consent`     |confirms the action explicitly |accidental clicks, forged cross-site requests; leaves an audit record 
|`Credential`  |enters the password again      |a stolen or unattended sign-in, a script injected into the page 
|`MultiFactor` |proves a second factor         |a stolen password as well 

A verifier of a higher level satisfies every action asking for a lower one. A consent cannot prove who sits in front of the browser - a script running in the page can confirm as well as the person can - so an action that has to withstand that asks for `Credential` or more.

### Requiring it
An endpoint declares the action; the check runs after its policies, so a caller who may not use the endpoint at all is refused as before and never asked anything:

```csharp
[Elevation<DeleteUserAction>(RequestMethod.DELETE)]   // only deletions; without a method every request
public sealed class UsersApi : IRestApi { ... }
```

Code that learns the affected resource only from the request binds the confirmation to it, so a confirmation for one record cannot be spent on another:

```csharp
elevationManager.Demand<DeleteUserAction>(request, subject: "user:" + id);   // throws ElevationRequiredException
var allowed = elevationManager.IsElevated(request, typeof(DeleteUserAction), "user:" + id);   // asks without spending
var held = elevationManager.HoldsElevation(request, typeof(DeleteUserAction));               // any resource, allows nothing
```

`HoldsElevation` serves a notice that tells the caller of the confirmations held and offers to give them up; the WebApp shows its elevation notice with it, so a confirmation bound to a resource is visible too.

### The round trip
1. The unconfirmed request is answered `403` with `{"error":"elevation_required","elevation":{...}}` and the header `X-WebExpress-Elevation: required`. The body carries a challenge the server signed for the caller's sign-in, the action and the subject, the translated name and description, the account that confirms, whether the confirmation holds for one execution only (`singleUse`), and the one `method` the caller confirms with, together with the inputs it asks for.
2. The caller proves it at `POST /api/auth/elevate?application=<id>` with `{"challenge":"...","method":"password","proof":{"password":"..."}}` and the header `X-WebExpress-Auth: 1`. The answer is `{"elevated":true,"expiresAt":...}`, or `403` with `elevation_failed` (try again), `elevation_rejected` (stale or foreign challenge; repeat the request for a fresh one) or `elevation_unavailable`. Failed proofs are throttled per identity (five per five minutes, answered `429`): each attempt is reserved in the token store every instance shares before the proof is checked, so parallel requests, also to several instances, never check more proofs than that; a right proof gives its attempt back.
3. The confirmation arrives in an http-only, `SameSite=Strict` cookie of the application (`__Host-wx-elevation-...`), and the request is repeated unchanged.

The WebUI transport does all of this for every control: it shows the prompt built from the challenge and sends the request again (see `WebExpress.WebUI/docs/js/elevation.md`). A page the browser navigates to cannot prompt before it exists. The server asks the identity providers for a prompt page (`IIdentityProvider.CreateElevationPrompt`; the WebApp renders one that opens the prompt and loads the page once confirmed) and falls back to the forbidden page explaining the requirement.

### Guarantees
- A confirmation is bound to the sign-in (its grant), the identity, the application, the action and the subject. Signing out or in again ends it; `DELETE /api/auth/elevate` gives up every confirmation of the sign-in, whichever copy of the cookie carries it - an older one, or the one another tab overwrote: it starts a new generation of the grant in the shared token store, and every confirmation of an earlier generation ends.
- A challenge confirms once, within five minutes. A single-use confirmation is spent atomically, so two concurrent requests cannot both use it.
- A confirmation that is not single-use ends after a pause as long as the lifetime of its action (`[ElevationLifetime]`): every use extends it, so the user working under it is not interrupted. No use carries it past eight hours after it was given (`ElevationManager.MaximumSpan`).
- A personal access token never confirms anything and is never asked: nobody is there to ask. An endpoint that automation has to reach is not marked privileged.
- Every step - challenged, granted, failed, rejected, used, dropped - is written to the log and announced on `IElevationManager.Audited` with the identity, action, subject, method, application and client address; the request and its proof never are.
- Without a configured `WebExpress:Authentication` section and token store nothing can be confirmed, and privileged actions are refused.

### Settings pages
Every setting page asks for `ManageSettingsAction` (`Credential`): even a signed-in user enters the password again before the settings open, and the confirmation covers every setting page of the application until it is given up or the user pauses for 15 minutes. While the confirmation holds, every WebApp page - not only the setting pages - shows a notice that the user works with elevated rights and a button that gives them up; rights nobody sees are rights nobody gives back. Showing the notice does not extend the confirmation. A setting page that declares an `[Elevation<T>]` of its own keeps it instead. The requirement can be switched off for all setting pages, or the pause set in seconds (at most an hour); the security settings page shows the values in force:

```json
{ "WebExpress": { "Security": { "ElevateSettings": true, "ElevateSettingsLifetime": 1800 } } }
```

### One method per challenge
A challenge offers exactly one method: the strongest that can serve the caller and reaches the level of the action. The level an action declares is a minimum, so an action that asks for `Consent` is confirmed with the password of a caller who has one, and with a mere confirmation only when no stronger method can serve them. Offering a choice would only invite the weaker proof. Among equally strong methods the first registered wins, so a plugin's method replaces the framework's. The confirmation endpoint accepts only the method the challenge offered.

### Further methods
The framework brings `ConsentElevationVerifier` (`consent`) and `PasswordElevationVerifier` (`password`, checked through the `LocalIdentityProvider` that knows the identity). A plugin adds a method - a one-time code, a security key, the approval of a second person - with a public sealed class implementing `IElevationVerifier`; it names its level, the inputs it asks for (`ElevationPromptField` with the kind `password`, `otp` or `text`) and decides alone whether a proof holds. A verifier of a plugin replaces the framework's one with the same method id. An identity signed in through OpenID Connect has no local password, so an action asking for `Credential` needs such a verifier to be confirmable at all.

## Health checks

The container health endpoint is documented in the [Health model](https://github.com/webexpress-framework/WebExpress/blob/main/docs/development_guide.md#health-model) section of the Development Guide. WebCore provides `/health` globally, and applications contribute critical dependency checks as public sealed `IHealth` components in `WebExpress.WebCore.WebHealth`. The `HealthManager` discovers these components through the plugin and application lifecycle. The guide includes the component model, a database example, the HTTP contract, and Docker and Kubernetes probe configuration.

## Plugin type catalog

An application's own extension points - every `public sealed` implementation of an interface any plugin ships - are collected by `PluginTypeCatalog<TItem>` in `WebExpress.WebCore.WebPlugin`, the building block the `HealthManager` uses for its checks. A manager holds it as a field: it sweeps the loaded plugins, follows the ones arriving and leaving, keeps track of which plugin provides which key and falls back to another plugin's offer when the provider leaves. The [Plugin type catalog](plugin-type-catalog.md) page describes the convention, the ownership rules, the binding per application and an example.

## Metrics

The Prometheus endpoint is documented in the [Metrics model](https://github.com/webexpress-framework/WebExpress/blob/main/docs/development_guide.md#metrics-model) section of the Development Guide. WebCore provides `/metrics` globally with request, error, login, active user, process, and runtime metrics. Applications record their own values with `MetricCounter`, `MetricGauge`, and `MetricHistogram` instruments, or report them at scrape time as public sealed `IMetric` components in `WebExpress.WebCore.WebMetrics`. The `MetricsManager` discovers these components through the plugin and application lifecycle and labels every series with its application. The guide includes an LDAP example, the list of framework metrics, the HTTP contract, and Prometheus, Kubernetes, and alerting configuration.

The endpoint is switched off by default, because the metrics reveal load and login failures to anyone who can reach the listener. Enable it explicitly, and set a scrape token when the listener is reachable from outside the cluster:

```json
{
  "WebExpress": {
    "Metrics": {
      "Enabled": true,
      "BearerToken": "a-long-random-secret"
    }
  }
}
```

The equivalent environment variables are `WEBEXPRESS_WebExpress__Metrics__Enabled` and `WEBEXPRESS_WebExpress__Metrics__BearerToken`. While the endpoint is off, `/metrics` is left to application routing. `Metrics:ActiveUserWindowMinutes` sets how recently a user must have sent an authenticated request to count as active (default `5`).

## Scripts and stylesheets

A page links the files of every include of its application. By default the files of an include are joined into one bundle per type, so a page loads them with a few requests instead of several hundred. A bundle keeps the declared order of its files, sits in the directory of its files (stylesheets from different directories are not joined, so their relative `url()` addresses stay valid) and, like every script and stylesheet, is addressed by the hash of its content and cached for a year. Script files are linked with `defer`: they load while the page is parsed and run in their order before `DOMContentLoaded`. The code a page adds as a script of its own (`AddHeaderScript`, `AddScript`) is deferred as well - it is emitted as a `data:` script carrying the nonce of the response - so it runs after the files it builds on, as it did while they were loaded synchronously.

The images and fonts a stylesheet addresses - the icon set, flags, backgrounds - are cached for a year as well. Every embedded `.svg`, `.png`, `.jpg`, `.jpeg`, `.gif`, `.webp`, `.avif`, `.ico`, `.bmp`, `.woff`, `.woff2`, `.ttf`, `.otf` and `.eot` file is mounted on its plain address and on one that carries the hash of its content, and a stylesheet is delivered with each relative `url()` of such a file rewritten to the hashed name (`url("../icons/bold.svg")` becomes `url("../icons/bold.<hash>.svg")`). The hash of a stylesheet is taken from that rewritten content, so changing a drawing gives the stylesheet - and the bundle it is part of - a new address on the next start; nothing is edited by hand. Absolute, external and `data:` urls are left as written, and the plain address of every file keeps working for links from elsewhere.

While developing, switch bundling off to link every file on its own, which keeps the file and line of a script error readable:

```json
{
  "WebExpress": {
    "Assets": {
      "Bundle": false
    }
  }
}
```

The equivalent environment variable is `WEBEXPRESS_WebExpress__Assets__Bundle`. A file of an include that is not mounted is logged as a warning in both modes.

Scripts, stylesheets and other text assets are answered compressed with brotli or gzip, whichever the client accepts and prefers (`Accept-Encoding`). Each representation is compressed once, on the first request that accepts it, and carries an entity tag of its own; responses name `Vary: Accept-Encoding`. Large content such as a bundle is compressed with brotli in the background, and clients receive gzip until it is done. A range request is always answered from the uncompressed file.

## Graceful shutdown

The container lifecycle is described in the [Graceful shutdown guide](graceful-shutdown.md). It covers `Shutdown: "graceful"`, the shared drain budget, background synchronization, resource ownership, and Docker and Kubernetes termination settings.

## Horizontal scaling

Several instances can serve one deployment behind a load balancer. The [Cluster model](https://github.com/webexpress-framework/WebExpress/blob/main/docs/development_guide.md#cluster-model) section of the Development Guide lists what each subsystem shares, the `WebExpress:Cluster` settings (shared state directory, peers, secret), `ShutdownDelaySeconds`, the store and transport extensions in `WebExpress.WebCore.WebCluster`, and Kubernetes and Docker Compose examples.

## Public server URI

Configure `WebExpress:ExternalUri` when the listener binding is not the URL used by clients, for example when WebExpress runs behind a reverse proxy. The server continues to bind to the addresses in `Endpoints`, while applications and components can obtain the public URL through `IHttpServerContext.ExternalUri`.

```json
{
  "WebExpress": {
	"Endpoints": [
	  { "Uri": "http://0.0.0.0:8080/" }
	],
	"ExternalUri": "https://www.example.com/"
  }
}
```

`ExternalUri` is optional. Leave it unset when the listener address is also the public URL.

## Server entry point

By default, a `GET` or `HEAD` request to `/` redirects to the application path when exactly one application is registered. With several applications, the server displays an overview containing their current names and links. With no applications, the overview displays an empty state. The overview supports English and German according to the request culture and requires no UI plugin.

For deployments with a `ContextPath`, the same behavior is available at that prefix with or without a trailing slash. Generated links and redirect targets include the prefix. Application URLs and their authentication checks remain unchanged. An application already mounted directly at an entry point retains that route, including when redirects are disabled.

To select one application even when several are installed, configure `WebExpress:Root:ApplicationId` in the active host's `settings/webexpress.settings.json`. The value is the registered application identifier exposed by `IApplicationContext.ApplicationId`, which is the application class's fully qualified name in lowercase. It is not the display name or URL. An unknown identifier displays the overview instead of redirecting to an arbitrary target.

```json
{
  "WebExpress": {
    "Root": {
      "ApplicationId": "example.plugin.application"
    }
  }
}
```

To always display the overview, set `WebExpress:Root:RedirectEnabled` to `false`. This setting takes precedence over `ApplicationId`. Omitting the `Root` block restores automatic selection. Apply configuration changes by restarting the host.

```json
{
  "WebExpress": {
    "Root": {
      "RedirectEnabled": false
    }
  }
}
```

For container configuration, the equivalent environment variables are `WEBEXPRESS_WebExpress__Root__ApplicationId` and `WEBEXPRESS_WebExpress__Root__RedirectEnabled`. Redirects use HTTP 302 with `Cache-Control: no-store` so application changes are reflected on the next visit. Root query parameters do not override the configured target or propagate to application links.

## Email delivery

For administration in a WebApp application, open **Settings > System > Email**. The page and its navigation entry are available only when the running manager has `WebExpress:Email:Enabled` set to `true`, and require the existing system access policy. An omitted or disabled email block hides the entry and makes the route unavailable. The page displays effective policy values, SMTP profiles and current provider registration without account names, passwords or provider-specific options. It remains read-only; configuration changes require a restart. Local status does not test network connectivity or delivery.

For application mail, use `IComponentHub.EmailManager` from `WebExpress.WebCore.WebEmail`. The shared manager supports plain text, HTML, alternative text and HTML bodies, To, Cc, Bcc, Reply-To and binary attachments. The built-in SMTP provider uses .NET sockets and TLS streams without additional mail packages, and plugins can register other delivery providers through `IEmailProvider`. The [Email model](https://github.com/webexpress-framework/WebExpress/blob/main/docs/development_guide.md#email-model) describes the contracts and lifecycle.

For SMTP configuration, add an `Email` block inside `WebExpress` in the host's settings JSON. Email is disabled when the block is omitted or `Enabled` is false. Profile names and provider names are case insensitive. Settings are bound when the component hub is created, so changes require a host restart.

```json
{
  "WebExpress": {
    "Email": {
      "Enabled": true,
      "DefaultProfile": "default",
      "DeduplicationHours": 168,
      "MaxAttachmentBytes": 26214400,
      "Profiles": {
        "default": {
          "Provider": "smtp",
          "From": "Example Service <service@example.org>",
          "Host": "smtp.example.org",
          "Port": 587,
          "Security": "StartTls",
          "TimeoutSeconds": 60
        }
      }
    }
  }
}
```

For authentication, supply `WEBEXPRESS_WebExpress__Email__Profiles__default__UserName` and `WEBEXPRESS_WebExpress__Email__Profiles__default__Password` through deployment secrets. Leave both unset for a relay that does not require authentication. The built-in provider uses username and password authentication; OAuth token acquisition and provider HTTP APIs belong in custom providers. `Options` holds provider-specific string values and is passed only to the selected implementation.

For transport protection, `StartTls` requires the server to advertise and complete STARTTLS. `SslOnConnect` starts TLS immediately and normally uses port 465. Normal server certificate and hostname validation remain enabled. `None` is intended for an explicitly selected local development relay and rejects configured credentials. The mail TLS settings do not change the HTTP development listener.

For submitting a notification, inject `IEmailManager` into a framework component or use the component hub property. Pass `applicationContext.ApplicationId.ToString()` as the stable application namespace. Persist and reuse a business delivery identifier when several replicas can process the same event. A newly constructed `EmailMessage` otherwise gets a new random identifier.

```csharp
using WebExpress.WebCore.WebEmail;

var message = new EmailMessage
{
    DeliveryId = "invoice-1042-notification-v1",
    To = ["Customer <customer@example.org>"],
    Subject = "Your invoice",
    TextBody = "Your invoice is attached.",
    HtmlBody = "<p>Your invoice is attached.</p>",
    Attachments =
    [
        new EmailAttachment
        {
            FileName = "invoice.txt",
            ContentType = "text/plain",
            Content = System.Text.Encoding.UTF8.GetBytes("Invoice 1042")
        }
    ]
};

EmailSendResult result = await emailManager.SendAsync
(
    applicationContext.ApplicationId.ToString(),
    message,
    cancellationToken: cancellationToken
);
```

For content ownership, the manager copies attachment bytes and recipient values before asynchronous work starts. Callers retain ownership of their data and must not mutate it during the call that creates the snapshot. Set only `TextBody` for plain text, only `HtmlBody` for HTML, or both for a MIME alternative. The application escapes untrusted values when generating HTML. Attachment filenames cannot contain directory separators or header control characters. The combined unencoded attachment limit defaults to 25 MiB; MIME encoding increases the transmitted size, and the provider can impose a smaller limit.

For named profiles, supply `profile: "transactional"` to `SendAsync` and configure the corresponding entry under `Profiles`. A message can override `From` and set `ReplyTo`. Profile selection is a routing convenience for trusted application code, not a permission boundary. Changing profiles does not bypass a claim for the same application and delivery identifier.

For delivery results, `Accepted` means the provider accepted the submission, not that it reached an inbox. `AlreadyAttempted` means the same logical delivery was already claimed and may still be running, may have succeeded, or may have an uncertain outcome. The API performs direct asynchronous submission and does not provide a durable outbox, background queue, bounce processing or automatic retries.

For failure handling, catch `EmailException` and inspect `Error`. `Disabled`, `Configuration`, `InvalidMessage`, `StoreUnavailable` and `Stopping` stop submission before calling the provider. `DeliveryFailed` and `Timeout` may follow partial recipient acceptance or a lost server acknowledgement. Caller cancellation uses `OperationCanceledException`. Do not expose `InnerException` to HTTP clients because provider diagnostics can contain sensitive data. The central log records `email.started`, `email.accepted`, `email.duplicate`, `email.cancelled` and `email.failed` with an opaque correlation hash; error entries contain the category and cause type without bodies, addresses, subject lines or credentials.

For cluster deployments, configure a shared `Cluster:StatePath` or install a shared `IClusterStore` on every replica. The manager atomically claims the application and delivery identifier before contacting the provider. A cluster configured with peers but without a shared store rejects sending. Standalone deployments use the in-memory store unless configured otherwise, so claims disappear on process restart. A shared file store preserves claims across restarts and must use a filesystem with the atomic operations described in the Cluster model.

For duplicate protection, claims remain for `DeduplicationHours`, including failed, cancelled and interrupted attempts. The default is 168 hours and the supported range is 1 through 8760 hours. A crash after claiming but before submission can therefore suppress an unsent message. After expiry the same identifier can be sent again. This policy prevents repeated attempts during the retention window but does not promise exactly-once delivery. Applications requiring durable recovery should retain an outbox in their primary database and reconcile uncertain outcomes with the provider before creating a new delivery identifier.

For graceful shutdown, admitted sends participate in `ServerLifetime` draining, and new sends are rejected when draining starts. The per-profile delivery deadline defaults to 60 seconds and accepts values from 1 through 300 seconds. Keep the default `Shutdown: "graceful"` with a sufficient shutdown budget when accepted messages should finish before shared resources are released. Immediate termination or an exhausted shutdown budget can leave the delivery outcome unknown.
