using System.Diagnostics.CodeAnalysis;
using System.Windows;
using Wafl.Clips;
using Wafl.Infrastructure;

namespace Wafl.Bench;

/// <summary>Runs one of the bench's windows until it's closed. WPF needs an STA thread, and the bench's
/// own main thread isn't one, so the window gets a thread of its own.</summary>
[ExcludeFromCodeCoverage]
internal static class WindowHost
{
    /// <summary>The review window on its own (<c>bench.ps1 review</c>).</summary>
    public static int RunReview(ClipLibrary library, AppPaths paths, BenchOptions options)
    {
        if (library.List().Count == 0)
        {
            Console.WriteLine($"No clips in {library.DirectoryPath}.");
            return 1;
        }

        return Run(() => new ReviewWindow(library, paths, options));
    }

    /// <summary>Runs the window <paramref name="create"/> makes, on an STA thread, until it's closed.</summary>
    public static int Run(Func<Window> create)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }
                    .Run(create());
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            Console.Error.WriteLine(failure);
            return 1;
        }

        return 0;
    }
}
