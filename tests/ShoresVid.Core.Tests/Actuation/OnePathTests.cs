using System.Reflection;
using System.Runtime.CompilerServices;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;

namespace ShoresVid.Core.Tests.Actuation;

/// <summary>
/// The "one path" check. It is a compile-level property as much as a test: Core's transport types
/// are internal, so the App assembly cannot name them, and the only friend assembly is the test
/// project that exercises the transport itself.
/// </summary>
public class OnePathTests
{
    [Fact]
    public void The_camera_transport_is_not_visible_outside_Core()
    {
        Assert.False(typeof(ICameraTransport).IsPublic);
        Assert.False(typeof(ViscaCameraTransport).IsPublic);
        Assert.True(typeof(CameraCommandService).IsPublic);
    }

    [Fact]
    public void Only_the_test_assembly_is_a_friend_of_Core()
    {
        var friends = typeof(CameraCommandService).Assembly
            .GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(attribute => attribute.AssemblyName)
            .ToArray();

        Assert.Equal(["ShoresVid.Core.Tests"], friends);
    }

    [Fact]
    public void No_public_Core_api_exposes_a_camera_transport()
    {
        var transportTypes = new[] { typeof(ICameraTransport), typeof(ViscaCameraTransport) };
        var exported = typeof(CameraCommandService).Assembly.GetExportedTypes();

        foreach (var type in exported)
        {
            foreach (var constructor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.DoesNotContain(constructor.GetParameters(), parameter =>
                    transportTypes.Contains(parameter.ParameterType));
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                Assert.DoesNotContain(transportTypes, transport => method.ReturnType == transport);
                Assert.DoesNotContain(method.GetParameters(), parameter =>
                    transportTypes.Contains(parameter.ParameterType));
            }

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                Assert.DoesNotContain(transportTypes, transport => property.PropertyType == transport);
            }
        }
    }

    [Fact]
    public void A_camera_command_cannot_be_invented_outside_the_guard_module()
    {
        // CameraCommand's only instance constructor is internal, so no other assembly can derive
        // a command that skips the policy.
        Assert.Empty(typeof(CameraCommand).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.True(typeof(CameraCommand).IsAbstract);
    }
}
