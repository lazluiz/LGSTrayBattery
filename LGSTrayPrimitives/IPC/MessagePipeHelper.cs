using MessagePipe;
using Microsoft.Extensions.DependencyInjection;

namespace LGSTrayPrimitives.IPC
{
    public static class MessagePipeHelper
    {
        public static void AddLGSMessagePipe(this IServiceCollection services, bool hostAsServer = false, string pipeName = "LGSTray")
        {
            services.AddMessagePipe(options =>
            {
                options.EnableCaptureStackTrace = true;
            })
            .AddNamedPipeInterprocess(pipeName, config =>
            {
                config.HostAsServer = hostAsServer;
            });
        }
    }
}
