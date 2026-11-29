using System;
using Tidesk.Domain.Constants;
using Tidesk.Domain.Entities;
using Tidesk.Domain.StateMachine;
using Xunit;

namespace Tidesk.Tests;

public class SecurityAndLifecycleTests
{
    [Fact]
    public void OnlyThreeAuthorizedRolesExist()
    {
        Assert.Equal(3, SecurityConstants.AuthorizedRoles.Count);
        Assert.Contains(SecurityConstants.RoleSolicitante, SecurityConstants.AuthorizedRoles);
        Assert.Contains(SecurityConstants.RoleAdminGeneral, SecurityConstants.AuthorizedRoles);
        Assert.Contains(SecurityConstants.RoleJefePracticas, SecurityConstants.AuthorizedRoles);
        Assert.DoesNotContain("coordinador", SecurityConstants.AuthorizedRoles);
        Assert.DoesNotContain("tecnico", SecurityConstants.AuthorizedRoles);
    }

    [Fact]
    public void JefePracticasCannotCloseOrResolveTickets()
    {
        var jpId = Guid.NewGuid();
        var ticket = new Ticket
        {
            Id = 1,
            Code = "TID-2026-0001",
            AssignedJpId = jpId
        };

        var closeAttempt = TicketStateMachine.ValidateTransition(
            TicketStateMachine.StatusTrabajoJpTerminado,
            TicketStateMachine.StatusCerrado,
            SecurityConstants.RoleJefePracticas,
            jpId,
            ticket);

        Assert.False(closeAttempt.IsAllowed);

        var resolveAttempt = TicketStateMachine.ValidateTransition(
            TicketStateMachine.StatusEnAtencion,
            TicketStateMachine.StatusResuelto,
            SecurityConstants.RoleJefePracticas,
            jpId,
            ticket);

        Assert.False(resolveAttempt.IsAllowed);
    }

    [Fact]
    public void JustinoCanResolveAndDefinitivelyCloseTickets()
    {
        var adminId = Guid.NewGuid();
        var ticket = new Ticket
        {
            Id = 1,
            Code = "TID-2026-0001"
        };

        var resolveResult = TicketStateMachine.ValidateTransition(
            TicketStateMachine.StatusTrabajoJpTerminado,
            TicketStateMachine.StatusResuelto,
            SecurityConstants.RoleAdminGeneral,
            adminId,
            ticket);

        Assert.True(resolveResult.IsAllowed);

        var closeResult = TicketStateMachine.ValidateTransition(
            TicketStateMachine.StatusResuelto,
            TicketStateMachine.StatusCerrado,
            SecurityConstants.RoleAdminGeneral,
            adminId,
            ticket);

        Assert.True(closeResult.IsAllowed);
    }

    [Fact]
    public void UnassignedJpCannotModifyTicketState()
    {
        var assignedJpId = Guid.NewGuid();
        var otherJpId = Guid.NewGuid();
        var ticket = new Ticket
        {
            Id = 2,
            Code = "TID-2026-0002",
            AssignedJpId = assignedJpId
        };

        var attempt = TicketStateMachine.ValidateTransition(
            TicketStateMachine.StatusAsignado,
            TicketStateMachine.StatusTrabajoJpTerminado,
            SecurityConstants.RoleJefePracticas,
            otherJpId,
            ticket);

        Assert.False(attempt.IsAllowed);
    }
}
