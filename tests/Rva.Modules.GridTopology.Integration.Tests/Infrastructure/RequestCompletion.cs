using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

/// <summary>
/// Signals when the first request whose path starts with <paramref name="pathPrefix"/> has left the host's whole
/// pipeline, including its exception handler. For tests whose client gives up on a request (FI-7) but must wait for
/// the server to finish it before looking at the database. Added outermost, before the application's middleware.
/// </summary>
internal sealed class RequestCompletion(string pathPrefix) : IStartupFilter
{
    private readonly TaskCompletionSource completed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task WaitAsync(TimeSpan timeout) => completed.Task.WaitAsync(timeout, TestContext.Current.CancellationToken);

    /// <summary>Whether that request has already left the pipeline, ex. to show a client gave up while it was running.</summary>
    public bool HasCompleted => completed.Task.IsCompleted;

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, inner) =>
        {
            try
            {
                await inner(context);
            }
            finally
            {
                if (context.Request.Path.StartsWithSegments(pathPrefix, StringComparison.Ordinal))
                    completed.TrySetResult();
            }
        });
        next(app);
    };
}
