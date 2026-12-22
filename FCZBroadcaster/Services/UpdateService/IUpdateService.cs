using System.Threading;
using System.Threading.Tasks;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.UpdateService
{
    public interface IUpdateService
    {
        Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default);
        void OpenUpdatePage(UpdateCheckResult result);
    }
}
