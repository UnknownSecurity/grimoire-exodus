using System;
using System.Collections.Generic;

namespace CommunityToolkit.Mvvm.DependencyInjection
{
    public sealed class Ioc : IServiceProvider
    {
        private readonly object _sync = new object();
        private volatile IServiceProvider _serviceProvider;

        public static Ioc Default { get; } = new Ioc();

        private Ioc()
        {
        }

        public bool IsConfigured
        {
            get { return _serviceProvider != null; }
        }

        public void ConfigureServices(IServiceProvider serviceProvider)
        {
            if (serviceProvider == null)
            {
                throw new ArgumentNullException(nameof(serviceProvider));
            }

            lock (_sync)
            {
                if (_serviceProvider != null)
                {
                    throw new InvalidOperationException("Ioc service provider is already configured.");
                }

                _serviceProvider = serviceProvider;
            }
        }

        public object GetService(Type serviceType)
        {
            if (serviceType == null)
            {
                throw new ArgumentNullException(nameof(serviceType));
            }

            IServiceProvider provider = _serviceProvider;
            if (provider == null)
            {
                throw new InvalidOperationException("The service provider has not been configured yet. Call Ioc.Default.ConfigureServices(...) first.");
            }

            return provider.GetService(serviceType);
        }

        public T GetService<T>()
        {
            object service = GetService(typeof(T));
            return service == null ? default(T) : (T)service;
        }

        public T GetRequiredService<T>()
        {
            IServiceProvider provider = _serviceProvider;
            if (provider == null)
            {
                throw new InvalidOperationException(
                    $"Cannot resolve '{typeof(T).FullName}': the service provider has not been configured. Call Ioc.Default.ConfigureServices(...) first.");
            }

            object service = provider.GetService(typeof(T));
            if (service == null)
            {
                throw new InvalidOperationException(
                    $"No service for type '{typeof(T).FullName}' has been registered.");
            }

            return (T)service;
        }

        public IEnumerable<T> GetServices<T>()
        {
            IServiceProvider provider = _serviceProvider;
            if (provider == null)
            {
                throw new InvalidOperationException(
                    $"Cannot resolve services for '{typeof(T).FullName}': the service provider has not been configured. Call Ioc.Default.ConfigureServices(...) first.");
            }

            object multiple = provider.GetService(typeof(IEnumerable<T>));
            if (multiple is IEnumerable<T> typedEnumerable)
            {
                return typedEnumerable;
            }

            object single = provider.GetService(typeof(T));
            if (single is T typedSingle)
            {
                return new[] { typedSingle };
            }

            return Array.Empty<T>();
        }
    }
}
