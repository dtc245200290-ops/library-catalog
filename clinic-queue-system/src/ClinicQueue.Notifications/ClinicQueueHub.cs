using Microsoft.AspNetCore.SignalR;

namespace ClinicQueue.Notifications;

public sealed class ClinicQueueHub : Hub
{
    public Task JoinDoctorQueue(int doctorId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, $"doctor-{doctorId}");

    public Task LeaveDoctorQueue(int doctorId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, $"doctor-{doctorId}");
}
