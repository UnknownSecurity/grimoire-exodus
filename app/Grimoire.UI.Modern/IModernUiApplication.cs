using Newtonsoft.Json.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.UI.Modern
{
    internal interface IAsyncModernUiApplication
    {
        Task<JToken> InvokeAsync(string method, JObject parameters, CancellationToken cancellation);
    }

    internal interface IModernUiApplication
    {
        JObject GetBootstrap();

        JToken Invoke(string method, JObject parameters);
    }
}
