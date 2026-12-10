using System.Reflection;
using System.Runtime.CompilerServices;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Cameras.Visca;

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
    public void The_raw_VISCA_wire_layer_is_not_visible_outside_Core()
    {
        // A public datagram link or encoder would let another assembly send VISCA bytes around
        // CameraCommandService. The wire layer is internal, and the test assembly is the only
        // friend, so this fails the moment one of these becomes public.
        var wireTypes = new[]
        {
            typeof(IViscaDatagramLink),
            typeof(UdpViscaDatagramLink),
            typeof(ViscaCommands),
            typeof(ViscaDatagram),
            typeof(ViscaPacketType),
            typeof(ViscaReply),
            typeof(ViscaReplyParser),
        };

        Assert.All(wireTypes, type => Assert.False(type.IsPublic, $"{type.Name} must not be public."));

        var exported = typeof(CameraCommandService).Assembly.GetExportedTypes();
        Assert.DoesNotContain(exported, type => wireTypes.Contains(type));
    }

    [Fact]
    public void No_public_Core_api_exposes_a_raw_VISCA_datagram_link_or_encoder()
    {
        var wireTypes = new[]
        {
            typeof(IViscaDatagramLink),
            typeof(UdpViscaDatagramLink),
            typeof(ViscaCommands),
            typeof(ViscaDatagram),
            typeof(ViscaPacketType),
            typeof(ViscaReply),
            typeof(ViscaReplyParser),
        };

        foreach (var type in typeof(CameraCommandService).Assembly.GetExportedTypes())
        {
            foreach (var constructor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.DoesNotContain(constructor.GetParameters(), parameter =>
                    wireTypes.Contains(parameter.ParameterType));
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                Assert.DoesNotContain(wireTypes, wire => method.ReturnType == wire);
                Assert.DoesNotContain(method.GetParameters(), parameter =>
                    wireTypes.Contains(parameter.ParameterType));
            }

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                Assert.DoesNotContain(wireTypes, wire => property.PropertyType == wire);
            }
        }
    }

    [Fact]
    public void A_new_camera_command_kind_cannot_be_derived_outside_the_guard_module()
    {
        // The concrete command records are public, but CameraCommand's only instance constructor
        // is internal, so no other assembly can derive a new command kind that skips the policy.
        Assert.Empty(typeof(CameraCommand).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.True(typeof(CameraCommand).IsAbstract);
    }
}
