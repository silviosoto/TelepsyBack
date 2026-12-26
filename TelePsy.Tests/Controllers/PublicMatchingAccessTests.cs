using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using TelePsy.API.Controllers;
using Xunit;

namespace TelePsy.Tests.Controllers
{
    public class PublicMatchingAccessTests
    {
        [Fact]
        public void PublicMatchingEndpoints_ShouldAllowAnonymousAccess()
        {
            var getOptionsMethod = typeof(PsychologistsController).GetMethod(nameof(PsychologistsController.GetMatchingOptions));
            var matchMethod = typeof(PsychologistsController).GetMethod(nameof(PsychologistsController.MatchPsychologists));
            var availableSlotsMethod = typeof(AppointmentsController).GetMethod(nameof(AppointmentsController.GetAvailableSlots));

            getOptionsMethod.Should().NotBeNull();
            getOptionsMethod!.GetCustomAttribute<AllowAnonymousAttribute>().Should().NotBeNull();

            matchMethod.Should().NotBeNull();
            matchMethod!.GetCustomAttribute<AllowAnonymousAttribute>().Should().NotBeNull();

            availableSlotsMethod.Should().NotBeNull();
            availableSlotsMethod!.GetCustomAttribute<AllowAnonymousAttribute>().Should().NotBeNull();

            typeof(LocationController).GetCustomAttribute<AllowAnonymousAttribute>().Should().NotBeNull();
        }
    }
}
