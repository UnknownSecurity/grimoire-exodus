using Newtonsoft.Json.Linq;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.UI.Modern
{
    internal sealed class RootModernUiApplication : IModernUiApplication, IAsyncModernUiApplication
    {
        private readonly Root root;

        public RootModernUiApplication(Root root)
        {
            this.root = root ?? throw new ArgumentNullException(nameof(root));
        }

        public JObject GetBootstrap()
        {
            return root.BuildModernUiBootstrap();
        }

        public JToken Invoke(string method, JObject parameters)
        {
            return root.InvokeModernUiAction(method, parameters ?? new JObject());
        }

        public Task<JToken> InvokeAsync(string method, JObject parameters, CancellationToken cancellation)
        {
            return root.InvokeModernUiActionAsync(method, parameters ?? new JObject(), cancellation);
        }
    }
}
