using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AngryDesk;
using Org.BouncyCastle.Crypto;

if (args is ["--caption-target"])
{
    CaptionTarget.Run();
    return;
}

// Run under separate standard Windows accounts in the isolated CI job.
if (args is ["--machine-id", string machineDir, string output])
{
    string legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AngryDesk");
    File.WriteAllText(output, DeviceIdentity.LoadForMachine(machineDir, legacy));
    return;
}

// The private relay harness starts a fresh WSS listener and supplies its public certificate.
if (args.Length != 3)
    throw new ArgumentException("Expected a loopback WSS URI, DER certificate and base64 frame marker.");
var endpoint = new Uri(args[0]);
using var certificate = X509CertificateLoader.LoadCertificateFromFile(args[1]);
byte[] marker = Convert.FromBase64String(args[2]);
Require(marker.Length == 32, "Unexpected marker size.");

using var untrustedHttp = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false };
using var untrustedInvoker = new HttpMessageInvoker(untrustedHttp);
using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
{
    var untrusted = InternetRelay.ForLoopback(endpoint, untrustedInvoker);
    try
    {
        using var stream = await untrusted.JoinByCodeAsync(Invitation.CreateCode(), deadline.Token);
        throw new InvalidOperationException("WSS accepted the untrusted relay.");
    }
    catch (WebSocketException error) when (HasCertificateError(error)) { }
}
Console.WriteLine("PASS WSS rejected the untrusted relay certificate");

using var http = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false };
http.SslOptions.CertificateChainPolicy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust };
http.SslOptions.CertificateChainPolicy.CustomTrustStore.Add(certificate);
using var trustedInvoker = new HttpMessageInvoker(http);
var relay = InternetRelay.ForLoopback(endpoint, trustedInvoker);
await DesktopRoundTrip.RunAsync(relay);
await DesktopRoundTrip.RunAsync(relay, withPassword: true);
await PasswordWindowTest.RunAsync(relay);
await PasswordWindowTest.RunAsync(relay, migrate: true);
await PasswordWindowTest.RunAsync(relay, request: true);
await TestRefusedRequestAsync(relay);
TestMachineIdentity();
await TestPasswordAsync(relay);
await TestFrameBoundariesAsync();
await TestWrongCodeAsync(relay);
await TestConsentAsync(relay, marker, allow: false);
await TestConsentAsync(relay, marker, allow: true);

static void TestMachineIdentity()
{
    string root = Directory.CreateTempSubdirectory().FullName;
    try
    {
        string shared = Path.Combine(root, "machine-one");
        string oldUser = Path.Combine(root, "user-one"), otherUser = Path.Combine(root, "user-two");
        string original = DeviceIdentity.LoadOrCreate(oldUser);
        Require(DeviceIdentity.LoadForMachine(shared, oldUser) == original, "Upgrade lost the original ID.");
        Require(DeviceIdentity.LoadForMachine(shared, otherUser) == original, "Windows profiles got different IDs.");
        string[] ids = new string[8];
        Parallel.For(0, ids.Length, i => ids[i] = DeviceIdentity.LoadForMachine(Path.Combine(root, "machine-two"), Path.Combine(root, "account" + i)));
        Require(ids.Distinct().Count() == 1 && ids[0] != original, "Concurrent creation or machine separation failed.");
        Console.WriteLine("PASS persistent machine identity, profile migration, second profile, separate machine directory and concurrent first start");
    }
    finally { Directory.Delete(root, recursive: true); }
}

static async Task TestRefusedRequestAsync(InternetRelay relay)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
    var id = Guid.NewGuid();
    string number = DeviceIdentity.DisplayNumber(id);
    var ready = Signal();
    var hostCode = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    var viewerCode = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    var consent = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    Task host = ScreenSession.ShareAsync(relay, number, id, ready.SetResult, _ => throw Unexpected(),
        () => throw Unexpected(), timeout.Token, _ => throw Unexpected(), approveRequest: (fingerprint, ct) =>
        { hostCode.SetResult(fingerprint); return consent.Task.WaitAsync(ct); });
    await ReadyOrFailureAsync(ready.Task, host, timeout.Token);
    Task viewer = ScreenSession.ViewAsync(relay, number, () => { }, (_, _) => throw Unexpected(), _ => throw Unexpected(),
        timeout.Token, requested: new RequestedDevice(number, id), compare: viewerCode.SetResult);
    Require(await hostCode.Task.WaitAsync(timeout.Token) == await viewerCode.Task.WaitAsync(timeout.Token), "Comparison failed.");
    consent.SetResult(false);
    await host.WaitAsync(timeout.Token);
    await AuthFailureAsync(viewer).WaitAsync(timeout.Token);
    Console.WriteLine("PASS fixed ID request refused with no identity, frame or input");
}

static async Task TestPasswordAsync(InternetRelay relay)
{
    Guid identity = Guid.NewGuid();
    string number = DeviceIdentity.DisplayNumber(identity);
    string first = Guid.NewGuid().ToString("N"), rotated = Guid.NewGuid().ToString("N");
    string dir = Directory.CreateTempSubdirectory().FullName;
    try
    {
        var store = new PasswordStore(dir, number);
        var old = PasswordKey.Derive(number, first);
        Require(store.Load() is null, "Password access was on by default.");
        store.Save(new PasswordProfile(old, SessionAccess.Control));
        var current = PasswordKey.Derive(number, rotated);
        store.Save(new PasswordProfile(current, SessionAccess.View));
        var profile = new PasswordStore(dir, number).Load()!;
        Require(profile.Access == SessionAccess.View && profile.Key.SessionProof().SequenceEqual(current.SessionProof()),
            "Windows did not restore the rotated credential and view-only permission.");
        byte[] bytes = File.ReadAllBytes(Path.Combine(dir, "password-access.dat"));
        Require(bytes.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(rotated)) < 0 &&
            bytes.AsSpan().IndexOf(Convert.FromHexString(new string(current.PakeSecret()))) < 0, "Unprotected credential on disk.");
        var wrongContact = PasswordKey.Derive(number, rotated, Guid.NewGuid());
        try { wrongContact.VerifyPeer(identity); throw Unexpected(); } catch (IOException) { }
        var book = new AddressBook(Path.Combine(dir, "contacts.json"));
        book.Save(number, "Studio");
        book.ToggleFavorite(number);
        book.RecordConnection(identity, DateTimeOffset.UtcNow);
        var saved = book.Read().Single();
        Require(saved.Id == identity.ToString("D") && saved.DisplayId == number && saved.Favorite && saved.Name == "Studio",
            "The numeric contact was not merged with its verified identity.");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ready = Signal();
        Task host = ScreenSession.ShareAsync(relay, number, identity, ready.SetResult,
            _ => throw Unexpected(), () => throw Unexpected(), deadline.Token, password: profile.Key);
        await ReadyOrFailureAsync(ready.Task, host, deadline.Token);
        Task viewer = ScreenSession.ViewAsync(relay, number, () => throw Unexpected(), (_, _) => throw Unexpected(),
            _ => throw Unexpected(), deadline.Token, password: old);
        var errors = await Task.WhenAll(AuthFailureAsync(host), AuthFailureAsync(viewer)).WaitAsync(deadline.Token);
        Require(errors.Any(e => e is CryptoException), "Old password did not fail peer authentication.");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        ready = Signal();
        var seen = Signal();
        var input = System.Threading.Channels.Channel.CreateBounded<DesktopInput>(1);
        input.Writer.TryWrite(new DesktopInput(InputAction.KeyDown, Value: 65));
        host = ScreenSession.ShareAsync(relay, number, identity, ready.SetResult,
            _ => Task.FromResult(profile.Access), () => [42], stop.Token, _ => throw Unexpected(), profile.Key);
        await ReadyOrFailureAsync(ready.Task, host, deadline.Token);
        var viewerKey = PasswordKey.Derive(number, rotated, Guid.Parse(saved.Id));
        viewer = ScreenSession.ViewAsync(relay, number, () => { }, (id, control) =>
            Require(id == identity && !control, "Wrong saved identity or view-only grant."),
            frame => { Require(frame.SequenceEqual(new byte[] { 42 }), "Wrong frame."); seen.TrySetResult(); },
            deadline.Token, input.Reader, viewerKey);
        await ReadyOrFailureAsync(seen.Task, viewer, deadline.Token);
        stop.Cancel();
        try { await host; throw Unexpected(); } catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        await AuthFailureAsync(viewer).WaitAsync(TimeSpan.FromSeconds(8));
        store.Remove();
        Require(new PasswordStore(dir, number).Load() is null, "Disabled credential survived reopening.");
        Console.WriteLine("PASS saved contact, DPAPI, password rotation and rejection, view-only frame, blocked input, stop and removal");
    }
    finally { Directory.Delete(dir, recursive: true); }
}

static async Task TestFrameBoundariesAsync()
{
    byte[][] ended = [[], [0, 0], [0, 0, 0, 3, 42]];
    foreach (byte[] bytes in ended)
    {
        using var source = new MemoryStream(bytes);
        try
        {
            await ScreenSession.ReadFrameAsync(source, new byte[4], CancellationToken.None);
            throw new InvalidOperationException("A partial or absent frame was accepted.");
        }
        catch (EndOfStreamException error)
        {
            Require((error.InnerException is EndOfStreamException) == (bytes.Length > 0),
                "Lost distinction between end of stream and truncated frame.");
        }
    }
    Console.WriteLine("PASS boundary EOF, truncated frame header and truncated frame body");
}

static async Task TestWrongCodeAsync(InternetRelay relay)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
    string code = Invitation.CreateCode();
    string wrong = code[..^1] + (code[^1] == '0' ? '1' : '0');
    Require(Invitation.Locator(code).SequenceEqual(Invitation.Locator(wrong)), "Test requires a matching locator.");
    var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    Task host = ScreenSession.ShareAsync(relay, code, Guid.NewGuid(), ready.SetResult,
        _ => throw Unexpected(), () => throw Unexpected(), deadline.Token);
    await ReadyOrFailureAsync(ready.Task, host, deadline.Token);
    Task viewer = ScreenSession.ViewAsync(relay, wrong, () => throw Unexpected(), (_, _) => throw Unexpected(),
        _ => throw Unexpected(), deadline.Token);
    Exception[] errors = await Task.WhenAll(AuthFailureAsync(host), AuthFailureAsync(viewer)).WaitAsync(deadline.Token);
    Require(errors.Any(e => e is CryptoException), "Wrong invitation did not fail cryptographic authentication.");
    Console.WriteLine("PASS same locator, wrong invitation secret rejected before consent");
}

static async Task<Exception> AuthFailureAsync(Task task)
{
    try { await task; }
    catch (Exception error) when (error is CryptoException or IOException or WebSocketException) { return error; }
    throw new InvalidOperationException("Wrong invitation was accepted.");
}

static async Task TestConsentAsync(InternetRelay relay, byte[] marker, bool allow)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(115));
    using var hostStop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
    string code = Invitation.CreateCode();
    Guid identity = Guid.NewGuid();
    byte[] payload = RandomNumberGenerator.GetBytes(96 * 1024);
    marker.CopyTo(payload, 0);
    var registered = Signal();
    var prompted = Signal();
    var waiting = Signal();
    var received = Signal();
    var decision = new TaskCompletionSource<SessionAccess>(TaskCreationOptions.RunContinuationsAsynchronously);
    var attemptedInput = System.Threading.Channels.Channel.CreateBounded<DesktopInput>(1);
    attemptedInput.Writer.TryWrite(new DesktopInput(InputAction.KeyDown, Value: 65));
    int captured = 0, accepted = 0, frames = 0;
    Task host = ScreenSession.ShareAsync(relay, code, identity, registered.SetResult,
        supported => { Require(supported, "Control negotiation failed."); prompted.SetResult(); return decision.Task.WaitAsync(hostStop.Token); },
        () =>
        {
            Require(decision.Task.IsCompletedSuccessfully && decision.Task.Result == SessionAccess.View, "Captured without consent.");
            int sequence = Interlocked.Increment(ref captured);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(payload.AsSpan(marker.Length), sequence);
            return payload;
        }, hostStop.Token, _ => throw new InvalidOperationException("Input applied without control permission."));
    await ReadyOrFailureAsync(registered.Task, host, deadline.Token);
    Task viewer = ScreenSession.ViewAsync(relay, code, waiting.SetResult, (id, control) =>
    {
        Require(decision.Task.IsCompletedSuccessfully && decision.Task.Result == SessionAccess.View, "Accepted without consent.");
        Require(!control && id == identity, "Unexpected peer identity.");
        Interlocked.Increment(ref accepted);
    }, bytes =>
    {
        int sequence = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(marker.Length));
        int count = Interlocked.Increment(ref frames);
        Require(Volatile.Read(ref accepted) == 1 && sequence == count &&
            bytes.AsSpan(0, marker.Length).SequenceEqual(marker) &&
            bytes.AsSpan(marker.Length + 4).SequenceEqual(payload.AsSpan(marker.Length + 4)), "Incorrect frame.");
        if (count == 180)
            received.TrySetResult();
    }, deadline.Token, attemptedInput.Reader);

    Task bothReady = Task.WhenAll(prompted.Task, waiting.Task);
    await Task.WhenAny(bothReady, host, viewer).WaitAsync(deadline.Token);
    if (!bothReady.IsCompletedSuccessfully)
        await (host.IsCompleted ? host : viewer);
    Require(bothReady.IsCompletedSuccessfully, "Session closed before the consent prompt.");
    await Task.Delay(200, deadline.Token);
    Require(!host.IsCompleted && !viewer.IsCompleted && captured == 0 && accepted == 0 && !received.Task.IsCompleted,
        "Data or identity passed while the consent decision was pending.");
    decision.SetResult(allow ? SessionAccess.View : SessionAccess.Deny);

    if (allow)
    {
        await ReadyOrFailureAsync(received.Task, viewer, deadline.Token);
        hostStop.Cancel(); // Same cancellation signal as the Stop button. Leave the viewer running.
        try { await host.WaitAsync(TimeSpan.FromSeconds(8)); throw Unexpected(); }
        catch (OperationCanceledException) when (hostStop.IsCancellationRequested && !deadline.IsCancellationRequested) { }
    }
    else
        await host.WaitAsync(TimeSpan.FromSeconds(8));

    // Only peer EOF/transport closure counts. A timeout or cancelling the viewer fails the test.
    try { await viewer.WaitAsync(TimeSpan.FromSeconds(8)); throw Unexpected(); }
    catch (Exception error) when (error is EndOfStreamException or WebSocketException ||
        error is IOException { InnerException: WebSocketException }) { }

    if (allow)
    {
        Require(captured > 0 && accepted == 1 && received.Task.IsCompletedSuccessfully, "Frame was not delivered.");
        Console.WriteLine("PASS explicit consent, correct peer ID, 180 consecutive 96 KiB frames, host Stop observed by viewer");
    }
    else
    {
        Require(captured == 0 && accepted == 0 && !received.Task.IsCompleted, "Denied session disclosed data.");
        Console.WriteLine("PASS explicit refusal closed the viewer before identity or frame delivery");
    }
}

static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

static async Task ReadyOrFailureAsync(Task signal, Task operation, CancellationToken token)
{
    await Task.WhenAny(signal, operation).WaitAsync(token);
    if (!signal.IsCompletedSuccessfully)
    {
        await operation;
        throw Unexpected();
    }
}

static bool HasCertificateError(Exception error)
{
    for (Exception? cause = error; cause != null; cause = cause.InnerException)
        if (cause is AuthenticationException) return true;
    return false;
}

static InvalidOperationException Unexpected() => new("Session reached an unexpected protocol stage.");
static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
