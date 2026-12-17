using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Serilog;

namespace Wafl.Sync;

/// <summary>
/// Signs in through the browser: listens on a random <c>127.0.0.1</c> port, opens the server's sign-in
/// page, and waits for the server to send the browser back to <c>/callback</c> with a code (the OAuth
/// loopback flow for desktop apps). The browser's tab gets a short page saying to go back to Wafl.
/// </summary>
/// <remarks>Glue over <see cref="HttpListener"/> and the browser; the decisions are <see cref="SignInCallback"/>'s.</remarks>
[ExcludeFromCodeCoverage]
internal sealed class LoopbackSignIn : ISignInBrowser
{
    // The server forgets a sign-in after 10 minutes, so there's no point waiting longer.
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(10);

    public async Task<SignInCallback> SignInAsync(string server, CancellationToken cancellationToken)
    {
        string state = SignInCallback.NewState();
        (HttpListener listener, int port) = Listen();
        using (listener)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(GiveUpAfter);
            using CancellationTokenRegistration stop = timeout.Token.Register(listener.Stop);

            Process.Start(new ProcessStartInfo(SignInCallback.StartAddress(server, port, state).AbsoluteUri) { UseShellExecute = true });

            while (true)
            {
                HttpListenerContext context;
                try
                {
                    context = await listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (timeout.IsCancellationRequested && ex is HttpListenerException or ObjectDisposedException)
                {
                    throw new OperationCanceledException(timeout.Token);
                }

                SignInCallback? callback = context.Request.Url?.AbsolutePath == "/callback"
                    ? SignInCallback.Parse(
                        context.Request.QueryString["code"],
                        context.Request.QueryString["error"],
                        context.Request.QueryString["state"],
                        state)
                    : null;
                Respond(context, callback);
                if (callback is not null)
                {
                    return callback;
                }
            }
        }
    }

    // A free port is found by letting the OS pick one, then listened on; another program could take it
    // in between, so try a few.
    private static (HttpListener Listener, int Port) Listen()
    {
        for (int attempt = 1; ; attempt++)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                listener.Start();
                return (listener, port);
            }
            catch (HttpListenerException ex) when (attempt < 5)
            {
                Log.Debug(ex, "Port {Port} was taken; trying another", port);
                listener.Close();
            }
        }
    }

    private static void Respond(HttpListenerContext context, SignInCallback? callback)
    {
        (int status, string message) = callback switch
        {
            null => (404, "This isn't the sign-in Wafl is waiting for."),
            { Code: not null } => (200, "You're signed in. You can close this tab and go back to Wafl."),
            _ => (200, "The sign-in didn't finish. Go back to Wafl to see why."),
        };
        byte[] body = Encoding.UTF8.GetBytes(
            $"<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Wafl</title></head>" +
            $"<body style=\"font-family:'Segoe UI',sans-serif;margin:3em\"><p>{WebUtility.HtmlEncode(message)}</p></body></html>");
        try
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength64 = body.Length;
            context.Response.OutputStream.Write(body);
            context.Response.Close();
        }
        catch (HttpListenerException ex)
        {
            // The browser went away; the sign-in still has its answer.
            Log.Debug(ex, "Couldn't answer the browser");
        }
    }
}
