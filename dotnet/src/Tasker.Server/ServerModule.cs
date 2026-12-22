using Autofac;
using Microsoft.Extensions.Hosting;
using Tasker.Core.Jobs;
using Tasker.Web.Auth;
using Tasker.Web.Jobs;

namespace Tasker.Server;

/// <summary>Регистрации, специфичные для серверного развёртывания.</summary>
public class ServerModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterInstance(new JobWorkerOptions());
        builder.RegisterType<JobWorker>().As<IHostedService>().SingleInstance();

        builder.RegisterInstance(new RefreshTokenCleanupOptions());
        builder.RegisterType<RefreshTokenCleanupHandler>().As<IJobHandler>().InstancePerLifetimeScope();
        builder.RegisterType<RefreshTokenCleanupScheduler>().As<IHostedService>().SingleInstance();
    }
}
