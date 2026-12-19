using System.Text.Json;
using WebExpress.WebCore.Test.Data;
using WebExpress.WebCore.Test.Fixture;
using WebExpress.WebCore.WebApplication;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebCore.WebCondition;
using WebExpress.WebCore.WebElevation;
using WebExpress.WebCore.WebEndpoint;
using WebExpress.WebCore.WebIdentity;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebPlugin;
using WebExpress.WebCore.WebSetting;
using WebExpress.WebCore.WebSettingPage;

namespace WebExpress.WebCore.Test.Manager
{
    /// <summary>
    /// Exercises the confirmation of privileged actions from the challenge over the proof to the
    /// execution, including the bindings that keep a confirmation from being spent elsewhere.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestElevationManager
    {
        /// <summary>
        /// The discovery registers the actions of the plugin with what their attributes declare,
        /// and the default asks for the password rather than a mere confirmation.
        /// </summary>
        [Fact]
        public void ActionsAreDescribedFromTheirAttributes()
        {
            // arrange
            using var fixture = new AuthenticationFixture();
            var manager = fixture.Hub.ElevationManager;

            // act
            var archive = manager.GetAction(fixture.Application, typeof(TestPrivilegedActionA));
            var delete = manager.GetAction(fixture.Application, typeof(TestPrivilegedActionB));

            // validation
            Assert.Contains(manager.Actions, x => x.Action == typeof(TestPrivilegedActionA) && x.ApplicationContext == fixture.Application);
            Assert.Equal("Archive data", archive.Name);
            Assert.Equal(ElevationAssurance.Consent, archive.Assurance);
            Assert.Equal(ElevationManager.DefaultLifetime, archive.Lifetime);
            Assert.False(archive.SingleUse);
            Assert.Equal(ElevationAssurance.Credential, delete.Assurance);
            Assert.Equal(TimeSpan.FromSeconds(60), delete.Lifetime);
            Assert.True(delete.SingleUse);
        }

        /// <summary>
        /// A confirmed action may be repeated while the confirmation lasts, and the cookie that
        /// carries it is out of reach of scripts and of other sites.
        /// </summary>
        /// <returns>A task that completes after the round trip has been verified.</returns>
        [Fact]
        public async Task ConfirmationHoldsForItsLifetime()
        {
            // arrange
            using var session = await Session.StartAsync();
            var challenge = session.Challenge(typeof(TestPrivilegedActionA));

            // act
            var response = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            var cookie = response.Header.Cookies[session.ElevationCookie];

            // validation
            Assert.Equal(200, response.Status);
            Assert.NotNull(cookie);
            Assert.True(cookie.HttpOnly && cookie.Secure);
            Assert.Equal("/", cookie.Path);
            Assert.Equal(Microsoft.AspNetCore.Http.SameSiteMode.Strict, response.Header.CookieSameSite[session.ElevationCookie]);
            session.Elevation = cookie.Value;
            Assert.True(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA)));
            session.Manager.Demand<TestPrivilegedActionA>(session.Request());
            session.Manager.Demand<TestPrivilegedActionA>(session.Request());

            session.Fixture.Clock.Now += ElevationManager.DefaultLifetime + TimeSpan.FromSeconds(1);
            Assert.False(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA)));
        }

        /// <summary>
        /// Working under a confirmation keeps it alive: every use extends it by the lifetime of
        /// the action, only a pause that long ends it, and no use carries it past the span a
        /// confirmation may be kept alive at most. Merely asking whether it holds extends nothing.
        /// </summary>
        /// <returns>A task that completes after the extensions have been verified.</returns>
        [Fact]
        public async Task UseExtendsTheConfirmationUpToItsSpan()
        {
            // arrange
            using var fixture = new AuthenticationFixture(accessTokenLifetime: TimeSpan.FromDays(1));
            using var session = await Session.StartAsync(fixture);
            var challenge = session.Challenge(typeof(TestPrivilegedActionA));
            var response = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            session.Elevation = response.Header.Cookies[session.ElevationCookie].Value;
            var step = ElevationManager.DefaultLifetime - TimeSpan.FromMinutes(1);

            // act & validation
            session.Fixture.Clock.Now += step;
            Assert.Null(session.Use(x => session.Manager.IsElevated(x, typeof(TestPrivilegedActionA))));

            session.Fixture.Clock.Now += step;
            Assert.False(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA)), "asking extended nothing");

            challenge = session.Challenge(typeof(TestPrivilegedActionA));
            response = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            session.Elevation = response.Header.Cookies[session.ElevationCookie].Value;
            var horizon = session.Fixture.Clock.GetUtcNow() + ElevationManager.MaximumSpan;

            // every demand would throw once the confirmation had ended
            while (session.Fixture.Clock.GetUtcNow() + step < horizon)
            {
                session.Elevation = session.Use(x => session.Manager.Demand<TestPrivilegedActionA>(x)) ?? session.Elevation;
                session.Fixture.Clock.Now += step;
            }

            session.Elevation = session.Use(x => session.Manager.Demand<TestPrivilegedActionA>(x)) ?? session.Elevation;
            session.Fixture.Clock.Now = horizon + TimeSpan.FromSeconds(1);
            Assert.False(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA)), "the span ends it");
        }

        /// <summary>
        /// The challenge tells the prompt what is confirmed, by whom and for how long, and offers
        /// one method: the strongest the caller has. An action that asks only for a confirmation
        /// is confirmed with the password of a caller who has one.
        /// </summary>
        /// <returns>A task that completes after the challenge has been verified.</returns>
        [Fact]
        public async Task ChallengeOffersTheStrongestMethodOnly()
        {
            // arrange
            using var session = await Session.StartAsync();

            // act
            var archive = session.Challenge(typeof(TestPrivilegedActionA));
            var delete = session.Challenge(typeof(TestPrivilegedActionB), "record-42");

            // validation
            Assert.Equal(403, archive.Response.Status);
            Assert.Equal("required", archive.Response.Header.CustomHeader[ElevationManager.HeaderName]);
            Assert.Equal("Archive data", archive.Body.GetProperty("name").GetString());
            Assert.Equal(session.Fixture.Application.ApplicationId, archive.Body.GetProperty("application").GetString());
            Assert.Equal("password", Method(archive.Body));
            Assert.Equal("password", Method(delete.Body));
            Assert.Equal("alice", archive.Body.GetProperty("account").GetString());
            Assert.False(archive.Body.GetProperty("singleUse").GetBoolean());
            Assert.True(delete.Body.GetProperty("singleUse").GetBoolean());
            Assert.Equal("record-42", delete.Body.GetProperty("subject").GetString());
            var field = delete.Body.GetProperty("method").GetProperty("fields")[0];
            Assert.Equal("password", field.GetProperty("name").GetString());
            Assert.Equal("password", field.GetProperty("kind").GetString());
        }

        /// <summary>
        /// A consent cannot stand in for the password an action asks for, a wrong password keeps
        /// the challenge for another try, and the right one confirms the action.
        /// </summary>
        /// <returns>A task that completes after the proofs have been verified.</returns>
        [Fact]
        public async Task CredentialActionNeedsThePassword()
        {
            // arrange
            using var session = await Session.StartAsync();
            var challenge = session.Challenge(typeof(TestPrivilegedActionB));

            // act
            var consent = await session.ElevateAsync(challenge.Token, ConsentElevationVerifier.MethodId);
            var wrong = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "wrong");
            var right = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");

            // validation
            Assert.Contains("elevation_unavailable", (string)consent.Content);
            Assert.Contains("elevation_failed", (string)wrong.Content);
            Assert.Null(wrong.Header.Cookies[session.ElevationCookie]);
            Assert.Equal(200, right.Status);
        }

        /// <summary>
        /// A single-use confirmation runs the action once; the same cookie presented again, as a
        /// replay would, confirms nothing.
        /// </summary>
        /// <returns>A task that completes after the spending has been verified.</returns>
        [Fact]
        public async Task SingleUseConfirmationIsSpentOnTheFirstExecution()
        {
            // arrange
            using var session = await Session.StartAsync();
            var challenge = session.Challenge(typeof(TestPrivilegedActionB));
            var response = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            session.Elevation = response.Header.Cookies[session.ElevationCookie].Value;

            // act
            var first = session.Request();
            session.Manager.Demand<TestPrivilegedActionB>(first);
            var replay = session.Request();

            // validation
            Assert.Throws<ElevationRequiredException>(() => session.Manager.Demand<TestPrivilegedActionB>(replay));
            Assert.False(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionB)));
        }

        /// <summary>
        /// A confirmation given for one resource covers neither another one nor the action as a whole.
        /// </summary>
        /// <returns>A task that completes after the binding has been verified.</returns>
        [Fact]
        public async Task ConfirmationIsBoundToItsSubject()
        {
            // arrange
            using var session = await Session.StartAsync();
            var challenge = session.Challenge(typeof(TestPrivilegedActionA), "record-42");
            var response = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            session.Elevation = response.Header.Cookies[session.ElevationCookie].Value;

            // act & validation
            Assert.True(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA), "record-42"));
            Assert.False(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA), "record-43"));
            Assert.False(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA)));
            Assert.False(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionB), "record-42"));
            Assert.DoesNotContain("record-42", session.Elevation);
        }

        /// <summary>
        /// A confirmation bound to a resource is held, so a notice can tell of it and offer to
        /// give it up, while it still allows the action for no other resource; a drop ends it.
        /// </summary>
        /// <returns>A task that completes after the held confirmation has been verified.</returns>
        [Fact]
        public async Task ConfirmationOfASubjectIsHeld()
        {
            // arrange
            using var session = await Session.StartAsync();
            Assert.False(session.Manager.HoldsElevation(session.Request(), typeof(TestPrivilegedActionA)), "nothing confirmed yet");
            var challenge = session.Challenge(typeof(TestPrivilegedActionA), "record-42");
            var response = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            session.Elevation = response.Header.Cookies[session.ElevationCookie].Value;

            // act & validation
            Assert.True(session.Manager.HoldsElevation(session.Request(), typeof(TestPrivilegedActionA)));
            Assert.False(session.Manager.HoldsElevation(session.Request(), typeof(TestPrivilegedActionB)));
            Assert.False(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA)), "holding allows nothing more");

            var drop = await session.Endpoint.HandleAsync(session.Fixture.Request(session.Headers(), "DELETE", AuthenticationEndpoint.ElevationPath));
            Assert.Equal(204, drop.Status);
            Assert.False(session.Manager.HoldsElevation(session.Request(), typeof(TestPrivilegedActionA)), "the drop ends it");
        }

        /// <summary>
        /// A challenge confirms once, and only for the sign-in it was issued to.
        /// </summary>
        /// <returns>A task that completes after the replay and the foreign use have been verified.</returns>
        [Fact]
        public async Task ChallengeIsSpentAndBoundToTheSignIn()
        {
            // arrange
            using var session = await Session.StartAsync();
            var challenge = session.Challenge(typeof(TestPrivilegedActionA));
            var other = await Session.StartAsync(session.Fixture, session.Endpoint);

            // act
            var foreign = await other.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            var first = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            var replay = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");

            // validation
            Assert.Contains("elevation_rejected", (string)foreign.Content);
            Assert.Equal(200, first.Status);
            Assert.Contains("elevation_rejected", (string)replay.Content);
        }

        /// <summary>
        /// A confirmation is bound to the grant it was given in: signed in anew, the browser's old
        /// confirmation cookie confirms nothing, and signing in or out removes it.
        /// </summary>
        /// <returns>A task that completes after the grant binding has been verified.</returns>
        [Fact]
        public async Task NewSignInEndsTheConfirmations()
        {
            // arrange
            using var session = await Session.StartAsync();
            var challenge = session.Challenge(typeof(TestPrivilegedActionA));
            var response = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            var elevation = response.Header.Cookies[session.ElevationCookie].Value;

            // act
            var again = await Session.StartAsync(session.Fixture, session.Endpoint, $"{session.ElevationCookie}={elevation}");
            again.Elevation = elevation;

            // validation
            Assert.Equal("", again.SignInResponse.Header.Cookies[session.ElevationCookie]?.Value);
            Assert.False(again.Manager.IsElevated(again.Request(), typeof(TestPrivilegedActionA)));
            Assert.Null(session.SignInResponse.Header.Cookies[session.ElevationCookie]);
        }

        /// <summary>
        /// Giving up the confirmations revokes them, so a copy of the cookie stops working too.
        /// </summary>
        /// <returns>A task that completes after the revocation has been verified.</returns>
        [Fact]
        public async Task DropRevokesEveryCopy()
        {
            // arrange
            using var session = await Session.StartAsync();
            var challenge = session.Challenge(typeof(TestPrivilegedActionA));
            var response = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            session.Elevation = response.Header.Cookies[session.ElevationCookie].Value;

            // act
            var drop = await session.Endpoint.HandleAsync(session.Fixture.Request(session.Headers(), "DELETE", AuthenticationEndpoint.ElevationPath));

            // validation
            Assert.Equal(204, drop.Status);
            Assert.Equal("", drop.Header.Cookies[session.ElevationCookie].Value);
            Assert.False(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA)));
        }

        /// <summary>
        /// A personal access token is never asked to confirm anything and cannot confirm either:
        /// nobody is there to ask.
        /// </summary>
        /// <returns>A task that completes after the refusals have been verified.</returns>
        [Fact]
        public async Task PersonalAccessTokenCannotElevate()
        {
            // arrange
            using var session = await Session.StartAsync();
            var token = session.Fixture.Manager.CreatePersonalAccessToken(session.User, session.Fixture.Application, TimeSpan.FromMinutes(5), []);
            var bearer = $"Authorization: Bearer {token}\r\n";
            var request = session.Fixture.Request(bearer);

            // act
            var demand = Assert.Throws<ElevationRequiredException>(() => session.Manager.Demand<TestPrivilegedActionA>(request)).Demand;
            var response = session.Manager.CreateElevationResponse(request, demand);
            var elevate = await session.Endpoint.HandleAsync(session.Fixture.Request("X-WebExpress-Auth: 1\r\n" + bearer, "POST",
                AuthenticationEndpoint.ElevationPath, "{\"challenge\":\"x\",\"method\":\"consent\"}"));

            // validation
            Assert.Contains("elevation_unavailable", (string)response.Content);
            Assert.Equal(401, elevate.Status);
        }

        /// <summary>
        /// Failed proofs are throttled per identity, while successful confirmations never are.
        /// </summary>
        /// <returns>A task that completes after the throttle has been verified.</returns>
        [Fact]
        public async Task FailedProofsAreThrottled()
        {
            // arrange
            using var session = await Session.StartAsync();
            var challenge = session.Challenge(typeof(TestPrivilegedActionB));

            // act
            for (var i = 0; i < 5; i++)
            {
                Assert.Contains("elevation_failed", (string)(await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "wrong")).Content);
            }

            var throttled = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");

            // validation
            Assert.Equal(429, throttled.Status);
        }

        /// <summary>
        /// Wrong proofs sent at once - to one instance or to several sharing the token store -
        /// are checked no more often than the limit allows: an attempt is reserved before the
        /// proof is checked, not booked after it failed.
        /// </summary>
        /// <returns>A task that completes after the burst has been answered.</returns>
        [Fact]
        public async Task ParallelProofsNeverExceedTheLimit()
        {
            // arrange
            using var session = await Session.StartAsync();
            var other = new AuthenticationEndpoint(session.Fixture.Hub, session.Fixture.Server);
            var challenge = session.Challenge(typeof(TestPrivilegedActionB));
            var body = JsonSerializer.Serialize(new { challenge = challenge.Token, method = PasswordElevationVerifier.MethodId, proof = new { password = "wrong" } });

            // act
            var answers = await Task.WhenAll(Enumerable.Range(0, 24).Select(i => Task.Run(() =>
                (i % 2 == 0 ? session.Endpoint : other).HandleAsync(session.Fixture.Request(session.Headers(), "POST", AuthenticationEndpoint.ElevationPath, body)))));

            // validation
            Assert.Equal(ElevationManager.MaximumFailures, answers.Count(x => ((string)x.Content).Contains("elevation_failed")));
            Assert.Equal(24 - ElevationManager.MaximumFailures, answers.Count(x => x.Status == 429));
        }

        /// <summary>
        /// A right proof gives its attempt back: a caller confirming many actions in a row is never
        /// throttled, and only wrong proofs use the limit up.
        /// </summary>
        /// <returns>A task that completes after the confirmations have been answered.</returns>
        [Fact]
        public async Task RightProofsGiveTheirAttemptBack()
        {
            // arrange
            using var session = await Session.StartAsync();
            var statuses = new List<int>();

            // act
            for (var i = 0; i < ElevationManager.MaximumFailures - 1; i++)
            {
                var wrong = session.Challenge(typeof(TestPrivilegedActionB), "record-" + i);
                statuses.Add((await session.ElevateAsync(wrong.Token, PasswordElevationVerifier.MethodId, "wrong")).Status);
            }

            for (var i = 0; i < 12; i++)
            {
                var right = session.Challenge(typeof(TestPrivilegedActionB), "item-" + i);
                statuses.Add((await session.ElevateAsync(right.Token, PasswordElevationVerifier.MethodId, "correct")).Status);
            }

            var last = session.Challenge(typeof(TestPrivilegedActionB), "last");
            var fifth = await session.ElevateAsync(last.Token, PasswordElevationVerifier.MethodId, "wrong");
            var sixth = await session.ElevateAsync(last.Token, PasswordElevationVerifier.MethodId, "correct");

            // validation
            Assert.All(statuses.Take(ElevationManager.MaximumFailures - 1), x => Assert.Equal(403, x));
            Assert.All(statuses.Skip(ElevationManager.MaximumFailures - 1), x => Assert.Equal(200, x));
            Assert.Contains("elevation_failed", (string)fifth.Content);
            Assert.Equal(429, sixth.Status);
        }

        /// <summary>
        /// An audit handler learns what happened, where and from where - never the request, whose
        /// body carries the proof.
        /// </summary>
        /// <returns>A task that completes after the audit events have been inspected.</returns>
        [Fact]
        public async Task AuditEventsCarryNoProof()
        {
            // arrange
            using var session = await Session.StartAsync();
            var events = new List<ElevationAuditEventArgs>();
            session.Manager.Audited += (_, e) => events.Add(e);
            var challenge = session.Challenge(typeof(TestPrivilegedActionB));

            // act
            await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");

            // validation
            Assert.DoesNotContain(typeof(ElevationAuditEventArgs).GetProperties(), x => typeof(IRequest).IsAssignableFrom(x.PropertyType) ||
                x.PropertyType == typeof(byte[]) || x.PropertyType == typeof(object));
            var granted = Assert.Single(events, x => x.Outcome == ElevationAuditOutcome.Granted);
            Assert.Equal(session.Fixture.Application, granted.Application);
        }

        /// <summary>
        /// An instance that has not used the confirmation of the setting pages yet accepts the
        /// answer to a challenge another instance issued for it.
        /// </summary>
        /// <returns>A task that completes after the confirmation has been answered.</returns>
        [Fact]
        public async Task AnotherInstanceAcceptsTheSettingsConfirmation()
        {
            // arrange
            using var session = await Session.StartAsync();
            var challenge = session.Challenge(typeof(ManageSettingsAction));
            var actions = (System.Collections.IList)typeof(ElevationManager)
                .GetField("_actions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .GetValue(session.Manager);

            // the instance answering has never described the action
            foreach (var known in actions.Cast<IPrivilegedActionContext>().Where(x => x.Action == typeof(ManageSettingsAction)).ToList())
            {
                actions.Remove(known);
            }

            // act
            var response = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");

            // validation
            Assert.Equal(200, response.Status);
        }

        /// <summary>
        /// Giving the confirmations up also reaches those an older copy of the cookie still carries:
        /// one replaced by a newer confirmation of the same action, and one pushed out of the cookie
        /// by many confirmations in a row.
        /// </summary>
        /// <returns>A task that completes after the older copies have been checked.</returns>
        [Fact]
        public async Task DropReachesWhatOlderCookiesCarry()
        {
            // arrange
            using var session = await Session.StartAsync();

            async Task<string> ConfirmAsync(string subject)
            {
                // asked without the cookie, so a confirmation held already is asked for anew
                var held = session.Elevation;
                session.Elevation = null;
                var challenge = session.Challenge(typeof(TestPrivilegedActionA), subject);
                session.Elevation = held;
                var response = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
                session.Elevation = response.Header.Cookies[session.ElevationCookie].Value;
                return session.Elevation;
            }

            var replaced = await ConfirmAsync("record-0");
            await ConfirmAsync("record-0");
            var pushedOut = await ConfirmAsync("record-1");

            for (var i = 2; i < 12; i++)
            {
                await ConfirmAsync("record-" + i);
            }

            // act
            session.Manager.Drop(session.Request());

            // validation
            session.Elevation = replaced;
            Assert.False(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA), "record-0"));
            session.Elevation = pushedOut;
            Assert.False(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA), "record-1"));
        }

        /// <summary>
        /// Two tabs confirming at once each answer with a cookie of their own, and the browser
        /// keeps only one of them. Giving the confirmations up still ends the one in the cookie
        /// the browser dropped, while confirming anew afterwards works again.
        /// </summary>
        /// <returns>A task that completes after the copies have been checked.</returns>
        [Fact]
        public async Task DropReachesTheCookieAnotherTabOverwrote()
        {
            // arrange
            using var session = await Session.StartAsync();
            var first = session.Challenge(typeof(TestPrivilegedActionA), "tab-1");
            var second = session.Challenge(typeof(TestPrivilegedActionA), "tab-2");
            var overwritten = (await session.ElevateAsync(first.Token, PasswordElevationVerifier.MethodId, "correct")).Header.Cookies[session.ElevationCookie].Value;
            var kept = (await session.ElevateAsync(second.Token, PasswordElevationVerifier.MethodId, "correct")).Header.Cookies[session.ElevationCookie].Value;
            session.Elevation = kept;

            // act
            session.Manager.Drop(session.Request());
            session.Elevation = overwritten;
            var stillHeld = session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA), "tab-1");
            session.Elevation = null;
            var again = session.Challenge(typeof(TestPrivilegedActionA), "tab-1");
            session.Elevation = (await session.ElevateAsync(again.Token, PasswordElevationVerifier.MethodId, "correct")).Header.Cookies[session.ElevationCookie].Value;

            // validation
            Assert.False(stillHeld, "the cookie the browser dropped confirms nothing either");
            Assert.True(session.Manager.IsElevated(session.Request(), typeof(TestPrivilegedActionA), "tab-1"), "confirming anew works");
        }

        /// <summary>
        /// A verifier a plugin brings is offered for an action no built-in method reaches, asks for
        /// its own inputs and decides alone whether the proof holds.
        /// </summary>
        /// <returns>A task that completes after the custom method has been verified.</returns>
        [Fact]
        public async Task CustomVerifierServesHigherAssurance()
        {
            // arrange
            using var session = await Session.StartAsync();
            var verifier = new CodeVerifier();
            session.Manager.RegisterVerifier(verifier, session.Fixture.Application);
            var challenge = session.Challenge(typeof(TestPrivilegedActionC));

            // act
            var wrong = await session.ElevateAsync(challenge.Token, "code", proof: new Dictionary<string, string> { ["code"] = "000000" });
            var right = await session.ElevateAsync(challenge.Token, "code", proof: new Dictionary<string, string> { ["code"] = "123456" });

            // validation
            Assert.Equal("code", Method(challenge.Body));
            Assert.Equal("otp", challenge.Body.GetProperty("method").GetProperty("fields")[0].GetProperty("kind").GetString());
            Assert.Contains("elevation_failed", (string)wrong.Content);
            Assert.Equal(200, right.Status);
            Assert.True(session.Manager.UnregisterVerifier(verifier, session.Fixture.Application));
        }

        /// <summary>
        /// The strongest method wins even over an action that asks for less, and it is the only
        /// one that confirms: a weaker proof the caller could also give is refused.
        /// </summary>
        /// <returns>A task that completes after both proofs have been answered.</returns>
        [Fact]
        public async Task OnlyTheChosenMethodConfirms()
        {
            // arrange
            using var session = await Session.StartAsync();
            var verifier = new CodeVerifier();
            session.Manager.RegisterVerifier(verifier, session.Fixture.Application);
            var challenge = session.Challenge(typeof(TestPrivilegedActionA));

            // act
            var consent = await session.ElevateAsync(challenge.Token, ConsentElevationVerifier.MethodId);
            var password = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            var code = await session.ElevateAsync(challenge.Token, "code", proof: new Dictionary<string, string> { ["code"] = "123456" });

            // validation
            Assert.Equal("code", Method(challenge.Body));
            Assert.Contains("elevation_unavailable", (string)consent.Content);
            Assert.Contains("elevation_unavailable", (string)password.Content);
            Assert.Equal(200, code.Status);
            Assert.True(session.Manager.UnregisterVerifier(verifier, session.Fixture.Application));
        }

        /// <summary>
        /// Without a method that reaches the action the caller is refused rather than asked.
        /// </summary>
        /// <returns>A task that completes after the refusal has been verified.</returns>
        [Fact]
        public async Task ActionWithoutReachableMethodIsRefused()
        {
            // arrange
            using var session = await Session.StartAsync();
            var request = session.Request();
            var demand = Assert.Throws<ElevationRequiredException>(() => session.Manager.Demand<TestPrivilegedActionC>(request)).Demand;

            // act
            var response = session.Manager.CreateElevationResponse(request, demand);

            // validation
            Assert.Equal(403, response.Status);
            Assert.Contains("elevation_unavailable", (string)response.Content);
        }

        /// <summary>
        /// An endpoint's requirement applies to the methods it names only, and each step of the
        /// confirmation is announced for an audit trail.
        /// </summary>
        /// <returns>A task that completes after the endpoint gate has been verified.</returns>
        [Fact]
        public async Task EndpointRequirementFollowsTheRequestMethod()
        {
            // arrange
            using var session = await Session.StartAsync();
            var outcomes = new List<ElevationAuditOutcome>();
            session.Manager.Audited += (_, e) => outcomes.Add(e.Outcome);
            var endpoint = new EndpointStub(session.Fixture.Application,
                EndpointManager.GetAttributeInstances(typeof(DeletingEndpoint).CustomAttributes));

            // act
            var read = session.Manager.CheckElevation(session.Request(), endpoint);
            var delete = session.Manager.CheckElevation(session.Request("DELETE"), endpoint);
            var challenge = session.Challenge(typeof(TestPrivilegedActionA));
            var response = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            session.Elevation = response.Header.Cookies[session.ElevationCookie].Value;
            var confirmed = session.Manager.CheckElevation(session.Request("DELETE"), endpoint);

            // validation
            Assert.Null(read);
            Assert.Equal(typeof(TestPrivilegedActionA), delete?.Action.Action);
            Assert.Null(confirmed);
            Assert.Equal(new[] { ElevationAuditOutcome.Challenged, ElevationAuditOutcome.Granted, ElevationAuditOutcome.Used }, outcomes);
        }

        /// <summary>
        /// Every setting page asks for the password again, even of a signed-in caller, and the
        /// confirmation holds for a quarter of an hour across the setting pages until it is
        /// given up.
        /// </summary>
        /// <returns>A task that completes after the setting pages have been opened.</returns>
        [Fact]
        public async Task SettingPagesAskForThePasswordUntilTheConfirmationIsGivenUp()
        {
            // arrange
            using var session = await Session.StartAsync();
            var pages = session.Fixture.Hub.SettingPageManager.SettingPages
                .Where(x => x.ApplicationContext == session.Fixture.Application)
                .ToList();

            // act
            var demand = session.Manager.CheckElevation(session.Request(), pages[0]);
            var before = session.Manager.IsElevated(session.Request(), typeof(ManageSettingsAction));
            var challenge = session.Challenge(typeof(ManageSettingsAction));
            var consent = await session.ElevateAsync(challenge.Token, ConsentElevationVerifier.MethodId);
            var granted = await session.ElevateAsync(challenge.Token, PasswordElevationVerifier.MethodId, "correct");
            session.Elevation = granted.Header.Cookies[session.ElevationCookie].Value;
            var open = pages.Select(page => session.Manager.CheckElevation(session.Request(), page)).ToList();
            var held = session.Manager.IsElevated(session.Request(), typeof(ManageSettingsAction));
            session.Manager.Drop(session.Request());
            var dropped = session.Manager.IsElevated(session.Request(), typeof(ManageSettingsAction));
            var again = session.Manager.CheckElevation(session.Request(), pages[0]);

            // validation
            Assert.NotEmpty(pages);
            Assert.All(pages, page => Assert.Contains(page.Attributes.OfType<IElevationAttribute>(), x => x.Action == typeof(ManageSettingsAction)));
            Assert.Equal(typeof(ManageSettingsAction), demand?.Action.Action);
            Assert.Equal(ElevationAssurance.Credential, demand?.Action.Assurance);
            Assert.False(before);
            Assert.Equal("password", Method(challenge.Body));
            Assert.Equal(403, consent.Status);
            Assert.All(open, Assert.Null);
            Assert.True(held);
            Assert.False(dropped);
            Assert.NotNull(again);
        }

        /// <summary>
        /// The operator sets the pause after which the setting pages ask again in the server
        /// configuration; a value past an hour is capped like any other.
        /// </summary>
        /// <param name="seconds">The configured pause, or null for the default.</param>
        /// <param name="minutes">The pause in force, in minutes.</param>
        [Theory]
        [InlineData(null, 15)]
        [InlineData(1800, 30)]
        [InlineData(86400, 60)]
        public void SettingPagesPauseFollowsTheConfiguration(int? seconds, int minutes)
        {
            // arrange
            var server = new HttpServer(UnitTestFixture.CreateHttpServerContextMock())
            {
                Settings = new HttpServerSettings { Security = new SecuritySettings { ElevateSettingsLifetime = seconds } }
            };
            var context = UnitTestFixture.CreateHttpServerContextMock(host: server);
            var hub = UnitTestFixture.CreateComponentHubMock(context);
            var application = hub.ApplicationManager.GetApplications(typeof(TestApplicationA)).FirstOrDefault();

            // act
            var action = hub.ElevationManager.GetAction(application, typeof(ManageSettingsAction));

            // validation
            Assert.Equal(TimeSpan.FromMinutes(minutes), action.Lifetime);
        }

        /// <summary>
        /// A navigation to a page that needs a confirmation is answered with the prompt page of
        /// the application's identity provider, which learns which action is asked for.
        /// </summary>
        /// <returns>A task that completes after the prompt page has been created.</returns>
        [Fact]
        public async Task IdentityProviderShowsThePromptPage()
        {
            // arrange
            using var session = await Session.StartAsync();
            var page = session.Fixture.Hub.SettingPageManager.SettingPages
                .First(x => x.ApplicationContext == session.Fixture.Application);
            var demand = session.Manager.CheckElevation(session.Request(), page);

            // act
            var response = session.Fixture.Manager.CreateElevationPrompt(session.Request(), page, session.User, demand);

            // validation
            Assert.Equal(PasswordProvider.PromptMarker + typeof(ManageSettingsAction).FullName, response?.Content);
        }

        /// <summary>
        /// The method a challenge offers.
        /// </summary>
        /// <param name="body">The elevation part of the challenge.</param>
        /// <returns>The method id.</returns>
        private static string Method(JsonElement body)
        {
            return body.GetProperty("method").GetProperty("method").GetString();
        }

        /// <summary>
        /// One signed-in browser: its credentials, and the requests it sends.
        /// </summary>
        private sealed class Session : IDisposable
        {
            private bool _ownsFixture;

            internal AuthenticationFixture Fixture { get; private init; }
            internal AuthenticationEndpoint Endpoint { get; private init; }
            internal IElevationManager Manager => Fixture.Hub.ElevationManager;
            internal MockIdentity User { get; private init; }
            internal string Access { get; private init; }
            internal IResponse SignInResponse { get; private init; }
            internal string Elevation { get; set; }
            internal string ElevationCookie => ElevationManager.CookieName(Fixture.Application);

            /// <summary>
            /// Signs a user in, on a fresh deployment or on one another session already uses.
            /// </summary>
            /// <param name="fixture">The deployment to share, or null for a fresh one.</param>
            /// <param name="endpoint">The endpoint to share, or null for a fresh one.</param>
            /// <param name="cookies">The cookies the browser already holds when it signs in, or null.</param>
            /// <returns>The signed-in session.</returns>
            internal static async Task<Session> StartAsync(AuthenticationFixture fixture = null, AuthenticationEndpoint endpoint = null, string cookies = null)
            {
                var owns = fixture is null;
                fixture ??= new AuthenticationFixture();
                endpoint ??= new AuthenticationEndpoint(fixture.Hub, fixture.Server);
                var provider = fixture.Hub.IdentityProviderManager.GetProviders(fixture.Application).OfType<PasswordProvider>().FirstOrDefault();

                if (provider is null)
                {
                    provider = new PasswordProvider();
                    fixture.Hub.IdentityProviderManager.Register(provider, fixture.Application);
                }

                var headers = "X-WebExpress-Auth: 1\r\n" + (cookies is null ? "" : $"Cookie: {cookies}\r\n");
                var login = await endpoint.HandleAsync(fixture.Request(headers, "POST",
                    "/api/auth/login", "{\"username\":\"alice\",\"password\":\"correct\"}"));

                return new Session
                {
                    _ownsFixture = owns,
                    Fixture = fixture,
                    Endpoint = endpoint,
                    User = provider.User,
                    Access = login.Header.Cookies[IdentityManager.AccessCookieName].Value,
                    SignInResponse = login
                };
            }

            /// <summary>
            /// Returns the cookie header the browser sends.
            /// </summary>
            /// <returns>The header line.</returns>
            internal string Headers()
            {
                var cookies = $"{IdentityManager.AccessCookieName}={Access}";

                if (Elevation is not null)
                {
                    cookies += $"; {ElevationCookie}={Elevation}";
                }

                return $"X-WebExpress-Auth: 1\r\nCookie: {cookies}\r\n";
            }

            /// <summary>
            /// Builds an ordinary request of the browser.
            /// </summary>
            /// <param name="method">The request method.</param>
            /// <returns>The request.</returns>
            internal RequestBase Request(string method = "GET")
            {
                return Fixture.Request(Headers(), method);
            }

            /// <summary>
            /// Runs code on a request and returns the confirmation cookie its response would carry.
            /// </summary>
            /// <param name="use">The code to run.</param>
            /// <returns>The renewed confirmation cookie, or null when the response sets none.</returns>
            internal string Use(Action<IRequest> use)
            {
                var request = Request();
                var response = new ResponseOK();
                use(request);
                Fixture.Hub.IdentityManager.ApplyAuthenticationCookies(request, response);

                return response.Header.Cookies[ElevationCookie]?.Value;
            }

            /// <summary>
            /// Runs an action without a confirmation and returns the challenge the server answers with.
            /// </summary>
            /// <param name="action">The action type.</param>
            /// <param name="subject">The resource, or null.</param>
            /// <returns>The challenge token, the elevation part of the body and the response.</returns>
            internal (string Token, JsonElement Body, IResponse Response) Challenge(Type action, string subject = null)
            {
                var request = Request();
                var demand = Assert.Throws<ElevationRequiredException>(() => Manager.Demand(request, action, subject)).Demand;
                var response = Manager.CreateElevationResponse(request, demand);
                var body = JsonDocument.Parse((string)response.Content).RootElement.GetProperty("elevation").Clone();

                return (body.GetProperty("challenge").GetString(), body, response);
            }

            /// <summary>
            /// Answers a challenge at the elevation endpoint.
            /// </summary>
            /// <param name="challenge">The challenge token.</param>
            /// <param name="method">The method.</param>
            /// <param name="password">The password, for the password method.</param>
            /// <param name="proof">The proof, for any other method.</param>
            /// <returns>The response.</returns>
            internal Task<IResponse> ElevateAsync(string challenge, string method, string password = null, Dictionary<string, string> proof = null)
            {
                proof ??= password is null ? [] : new Dictionary<string, string> { ["password"] = password };
                var body = JsonSerializer.Serialize(new { challenge, method, proof });

                return Endpoint.HandleAsync(Fixture.Request(Headers(), "POST", AuthenticationEndpoint.ElevationPath, body));
            }

            /// <summary>
            /// Releases the deployment when the session created it.
            /// </summary>
            public void Dispose()
            {
                if (_ownsFixture)
                {
                    Fixture.Dispose();
                }
            }
        }

        /// <summary>
        /// A local directory with one user whose password is "correct".
        /// </summary>
        private sealed class PasswordProvider : LocalIdentityProvider
        {
            /// <summary>
            /// Gets the user of the directory.
            /// </summary>
            internal MockIdentity User { get; } = new(Guid.NewGuid(), "alice", "alice@example.test", IdentityManager.HashPassword("correct"));

            /// <summary>
            /// Supplies the user.
            /// </summary>
            /// <returns>The identities of the directory.</returns>
            public override IEnumerable<IIdentity> GetIdentities() => [User];

            /// <summary>
            /// The start of the content of the prompt page, followed by the action asked for.
            /// </summary>
            internal const string PromptMarker = "prompt:";

            /// <summary>
            /// Shows a prompt page that names the action it asks for.
            /// </summary>
            /// <param name="request">The request.</param>
            /// <param name="initiator">The page navigated to.</param>
            /// <param name="identity">The signed-in identity.</param>
            /// <param name="demand">The action to confirm.</param>
            /// <returns>The prompt page.</returns>
            public override IResponse CreateElevationPrompt(IRequest request, WebPage.IPageContext initiator, IIdentity identity, ElevationDemand demand) =>
                new ResponseOK { Content = PromptMarker + demand.Action.Action.FullName };
        }

        /// <summary>
        /// A second factor that accepts one fixed code.
        /// </summary>
        private sealed class CodeVerifier : IElevationVerifier
        {
            public string Method => "code";
            public string Name => "One-time code";
            public ElevationAssurance Assurance => ElevationAssurance.MultiFactor;
            public IEnumerable<ElevationPromptField> Fields => [new ElevationPromptField("code", "otp", "Code")];
            public bool CanVerify(ElevationVerificationContext context) => true;
            public bool Verify(ElevationVerificationContext context, IReadOnlyDictionary<string, string> proof) =>
                proof.TryGetValue("code", out var code) && code == "123456";
        }

        /// <summary>
        /// An endpoint whose deletions are privileged.
        /// </summary>
        [Elevation<TestPrivilegedActionA>(RequestMethod.DELETE)]
        private sealed class DeletingEndpoint
        {
        }

        /// <summary>
        /// The parts of an endpoint context the elevation gate reads.
        /// </summary>
        private sealed class EndpointStub(IApplicationContext application, IEnumerable<Attribute> attributes) : IEndpointContext
        {
            public IComponentId EndpointId => new ComponentId("test.endpoint");
            public IPluginContext PluginContext => null;
            public IApplicationContext ApplicationContext => application;
            public IEnumerable<ICondition> Conditions => [];
            public bool Cache => false;
            public bool IncludeSubPaths => false;
            public IRoute Route => null;
            public IEnumerable<Attribute> Attributes => attributes;
            public IEnumerable<IIdentityPolicy> Policies => [];
        }
    }
}
