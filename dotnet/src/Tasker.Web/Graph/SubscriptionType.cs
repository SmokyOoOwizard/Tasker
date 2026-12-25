using Tasker.Core;
using HotChocolate;
using HotChocolate.Types;
using Microsoft.AspNetCore.Http;
using Tasker.Core.Projects;
using Tasker.Core.Workspace;
using Tasker.Web.Graph.Types;
using Tasker.Web.Workspaces;

namespace Tasker.Web.Graph;

internal sealed class SubscriptionType : ObjectType
{
    protected override void Configure(IObjectTypeDescriptor descriptor)
    {
        descriptor.Name("Subscription");

        descriptor.Field("workspaceChanges")
            .Returns<WorkspaceChangeType>()
            .Use(QueryType.SignedIn)
            .Resolve(x => x.GetEventMessage<WorkspaceChange>())
            .Subscribe(async x =>
            {
                if (x.Mode() == TaskerMode.Server)
                {
                    // Подписка сервера: вход — как у остальных чтений (JWT), проекты — только доступные
                    // текущему пользователю. Доступ проверяется на каждом событии.
                    if (x.Service<IHttpContextAccessor>().HttpContext?.User.Identity?.IsAuthenticated != true)
                        throw TaskerErrors.AuthRequired();

                    var access = x.Service<IProjectAccess>();
                    var visible = await access.VisibleProjectIds(x.RequestAborted);
                    var filter = new ServerProjectChangeFilter(access, visible);
                    return x.Service<ServerWorkspaceEvents>().Watch(filter.Allows, x.RequestAborted);
                }

                x.RequireWorkspace("workspaceChanges");
                var workspace = x.Service<IHttpContextAccessor>().HttpContext?.Features.Get<WorkspaceFeature>()
                    ?? throw Tasker.Core.TaskerErrors.WorkspaceNotInAddress("workspaceChanges needs a workspace address: /w/{folder}/api/graphql");
                return x.Service<WorkspaceEvents>().Watch(workspace.Closing, x.RequestAborted);
            });
    }
}
