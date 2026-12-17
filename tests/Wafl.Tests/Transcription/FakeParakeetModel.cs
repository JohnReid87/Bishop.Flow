using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Wafl.Transcription;

namespace Wafl.Tests.Transcription;

/// <summary>A tiny four-file Parakeet model, and an HTTP handler that serves its files.</summary>
internal static class FakeParakeetModel
{
    public static (ParakeetModel Model, Dictionary<string, string> Files) Create()
    {
        var files = new Dictionary<string, string>
        {
            ["encoder.int8.onnx"] = "encoder-bytes",
            ["decoder.int8.onnx"] = "decoder-bytes",
            ["joiner.int8.onnx"] = "joiner-bytes",
            ["tokens.txt"] = "tokens",
        };
        var model = new ParakeetModel(
            "parakeet-test", "Test", UsesGpu: false, "owner/repo", new string('a', 40), "parakeet-test",
            "encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx",
            [.. files.Select(f => new ParakeetModelFile(
                f.Key, f.Value.Length, f.Key.EndsWith(".onnx", StringComparison.Ordinal) ? Sha256Hex(f.Value) : null))]);
        return (model, files);
    }

    public static string Sha256Hex(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Serves each file name's content; anything else is a 404.</summary>
    public sealed class Handler(Dictionary<string, string> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string name = request.RequestUri!.Segments[^1];
            return Task.FromResult(files.TryGetValue(name, out string? content)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
