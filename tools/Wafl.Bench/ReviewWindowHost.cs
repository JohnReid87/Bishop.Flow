using System.Diagnostics.CodeAnalysis;
using System.Windows;
using Wafl.Clips;
using Wafl.Infrastructure;

namespace Wafl.Bench;

/// <summary>Runs <see cref="ReviewWindow"/> until it's closed. WPF needs an STA thread, and the bench's
/// own main thread isn't one, so the window gets a thread of its own.</summary>
[ExcludeFromCodeCoverage]
internal static class ReviewWindowHost
{
    public static int Run(ClipLibrary library, AppPaths paths, BenchOptions options)
    {
        if (library.List().Count == 0)
        {
            Console.WriteLine($"No clips in {library.DirectoryPath}.");
            return 1;
        }

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }
                    .Run(new ReviewWindow(library, paths, options));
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
