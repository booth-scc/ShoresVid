using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.ML.OnnxRuntime;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Cameras.Visca;

namespace ShoresVid.Core.Tests.Actuation;

/// <summary>
/// The "one path" check. It is a compile-level property as much as a test: Core's transport types
/// are internal, so the App assembly cannot name them, and the only friend assemblies are the two
/// test projects (one exercises the transport, one reads the guard's loaded calibration).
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
    public void Only_the_test_assemblies_are_friends_of_Core()
    {
        var friends = typeof(CameraCommandService).Assembly
            .GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(attribute => attribute.AssemblyName)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["ShoresVid.App.Tests", "ShoresVid.Core.Tests"], friends);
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
    public void Every_type_in_the_VISCA_namespace_is_internal_except_the_options_type()
    {
        // Listing the seven known wire types by hand was the hole: a new public encoder or link
        // would pass the old checks. Scan the whole namespace instead, with one justified
        // allow-list entry — ViscaCameraOptions is configuration, not wire code, and the transport
        // factory needs callers to be able to construct it.
        Type[] publicOptions = [typeof(ViscaCameraOptions)];

        var viscaTypes = typeof(CameraCommandService).Assembly
            .GetTypes()
            .Where(type => type.Namespace == "ShoresVid.Core.Cameras.Visca")
            .ToArray();

        Assert.NotEmpty(viscaTypes);

        foreach (var type in viscaTypes)
        {
            if (publicOptions.Contains(type))
            {
                continue;
            }

            Assert.False(
                type.IsVisible,
                $"{type.FullName} is visible outside ShoresVid.Core; only the options type may be public.");
        }

        // The allow-list itself must stay a configuration type, not an encoder or a link.
        var allowed = Assert.Single(publicOptions);
        Assert.Equal(nameof(ViscaCameraOptions), allowed.Name);
        Assert.DoesNotContain(
            viscaTypes.Where(type => type.IsVisible),
            type => type.Name.Contains("Command", StringComparison.Ordinal) ||
                    type.Name.Contains("Datagram", StringComparison.Ordinal) ||
                    type.Name.Contains("Link", StringComparison.Ordinal) ||
                    type.Name.Contains("Encoder", StringComparison.Ordinal));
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
    public void The_follow_steering_surface_is_internal_and_not_a_public_command_kind()
    {
        Assert.False(typeof(FollowSteer).IsPublic);
        var exported = typeof(CameraCommandService).Assembly.GetExportedTypes();
        Assert.DoesNotContain(exported, type =>
            type.Name.Contains("FollowSteer", StringComparison.Ordinal) ||
            type.Name.Contains("Transport", StringComparison.Ordinal) ||
            type.Name.Contains("Datagram", StringComparison.Ordinal) ||
            type.Name.Contains("Encoder", StringComparison.Ordinal));
    }

    [Fact]
    public void The_public_camera_and_actuation_type_surface_is_exactly_allowlisted()
    {
        // Exact allow-list rather than a name scan: any new public wrapper or wire type in the
        // camera/actuation namespaces changes this list and must justify itself here.
        var expected = new[]
        {
            "ShoresVid.Core.Actuation.CameraCommand",
            "ShoresVid.Core.Actuation.CameraCommandService",
            "ShoresVid.Core.Actuation.CameraStatus",
            "ShoresVid.Core.Actuation.CommandOutcome",
            "ShoresVid.Core.Actuation.CommandOutcome+Applied",
            "ShoresVid.Core.Actuation.CommandOutcome+NeedsConfirmation",
            "ShoresVid.Core.Actuation.CommandOutcome+Refused",
            "ShoresVid.Core.Actuation.ConfirmationRequest",
            "ShoresVid.Core.Actuation.PanTiltNudge",
            "ShoresVid.Core.Actuation.RecallShot",
            "ShoresVid.Core.Actuation.StartFollowCommand",
            "ShoresVid.Core.Actuation.StopCamera",
            "ShoresVid.Core.Actuation.ZoomStep",
            "ShoresVid.Core.Cameras.CameraConnectionState",
            "ShoresVid.Core.Cameras.CameraMoveOutcome",
            "ShoresVid.Core.Cameras.CameraMoveResult",
            "ShoresVid.Core.Cameras.CameraPosition",
            "ShoresVid.Core.Cameras.CameraStateChangedEventArgs",
            "ShoresVid.Core.Cameras.Visca.ViscaCameraOptions",
        }.OrderBy(name => name, StringComparer.Ordinal).ToArray();

        var actual = typeof(CameraCommandService).Assembly
            .GetExportedTypes()
            .Where(type =>
                type.Namespace == "ShoresVid.Core.Cameras" ||
                type.Namespace == "ShoresVid.Core.Cameras.Visca" ||
                type.Namespace == "ShoresVid.Core.Actuation")
            .Select(type => type.FullName!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void CameraCommandService_public_methods_are_exactly_the_guarded_entry_points()
    {
        var actual = typeof(CameraCommandService)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(method =>
                $"{TypeName(method.ReturnType)} {method.Name}(" +
                string.Join(", ", method.GetParameters().Select(parameter => TypeName(parameter.ParameterType))) + ")")
            .OrderBy(signature => signature, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            new[]
            {
                "ValueTask DisposeAsync()",
                "Void Cancel(String)",
                "Task<CommandOutcome> ConfirmAsync(String, String, CameraCommand, CancellationToken)",
                "Task<CommandOutcome> ExecuteAsync(String, CameraCommand, CancellationToken)",
                "Task<CommandOutcome> NudgeAsync(String, Int32, Int32, CancellationToken)",
                "Task<CommandOutcome> RecallAsync(String, String, CancellationToken)",
                "Void ReloadShots(IReadOnlyList<ShotConfig>)",
                "Task<CommandOutcome> StartFollowAsync(String, CancellationToken)",
                "CameraStatus Status(String)",
                "Task<CommandOutcome> SteerFollowAsync(String, Int32, Int32, CancellationToken)",
                "Task<CommandOutcome> SteerFollowAsync(String, Int32, Int32, Int32, CancellationToken)",
                "Task<CommandOutcome> StopAsync(String, CancellationToken)",
                "Task<CommandOutcome> StopFollowAsync(String, CancellationToken)",
                "Task<CommandOutcome> ZoomAsync(String, Int32, CancellationToken)",
            }.OrderBy(signature => signature, StringComparer.Ordinal).ToArray(),
            actual);

        Assert.DoesNotContain(actual, signature => signature.Contains("StopFollow(", StringComparison.Ordinal));
    }

    [Fact]
    public void The_internal_camera_transport_has_exactly_one_steering_operation()
    {
        var methods = typeof(ICameraTransport)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(method => !method.IsSpecialName)
            .Select(method =>
                $"{method.Name}({string.Join(", ", method.GetParameters().Select(parameter => TypeName(parameter.ParameterType)))})")
            .OrderBy(signature => signature, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            [
                "FollowSteerAsync(Int32, Int32, Int32, CancellationToken)",
                "MoveToAsync(UInt16, UInt16, Byte, Byte, CancellationToken)",
                "PollPositionAsync(CancellationToken)",
                "StopAsync(CancellationToken)",
                "ZoomToAsync(UInt16, CancellationToken)",
            ],
            methods);
        Assert.Null(typeof(ICameraTransport).GetMethod("SteerFollowAsync"));
    }

    [Fact]
    public void No_public_Core_member_exposes_an_internal_type()
    {
        var assembly = typeof(CameraCommandService).Assembly;
        var internalTypes = assembly.GetTypes().Where(type => !type.IsVisible).ToHashSet();

        foreach (var type in assembly.GetExportedTypes())
        {
            var members = new List<MemberInfo>();
            members.AddRange(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance));
            members.AddRange(type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly));
            members.AddRange(type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly));
            members.AddRange(type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly));

            foreach (var member in members)
            {
                var referenced = member switch
                {
                    MethodBase method => method.GetParameters().Select(parameter => parameter.ParameterType)
                        .Append((method as MethodInfo)?.ReturnType ?? typeof(void)),
                    PropertyInfo property => [property.PropertyType],
                    FieldInfo field => [field.FieldType],
                    _ => [],
                };

                foreach (var referencedType in referenced)
                {
                    var exposed = new[] { referencedType }
                        .Concat(referencedType.IsArray ? [referencedType.GetElementType()!] : [])
                        .Concat(referencedType.IsGenericType ? referencedType.GetGenericArguments() : [])
                        .Where(candidate => candidate is not null);

                    foreach (var candidate in exposed)
                    {
                        Assert.False(
                            internalTypes.Contains(candidate),
                            $"{type.FullName}.{member.Name} exposes internal type {candidate.FullName}");
                    }
                }
            }
        }
    }

    [Fact]
    public void No_public_Core_api_exposes_an_ONNX_Avalonia_NDI_or_transport_type_anywhere()
    {
        var exported = typeof(CameraCommandService).Assembly.GetExportedTypes();
        var violations = FindForbiddenSurfaceReferences(exported).ToArray();
        Assert.True(
            violations.Length == 0,
            "Forbidden types leaked through the public Core surface:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void The_public_surface_scanner_catches_a_leaky_type()
    {
        var violations = FindForbiddenSurfaceReferences([typeof(LeakyPublicSurface)]).ToArray();
        Assert.Contains(violations, violation => violation.Contains("InferenceSession", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("ICameraTransport", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("NdiRuntime", StringComparison.Ordinal));
    }

    private static IEnumerable<string> FindForbiddenSurfaceReferences(IEnumerable<Type> types)
    {
        var coreAssembly = typeof(CameraCommandService).Assembly;
        foreach (var owner in types)
        {
            foreach (var (member, referenced) in SurfaceTypes(owner))
            {
                foreach (var candidate in Expand(referenced))
                {
                    if (IsForbiddenSurfaceType(candidate, coreAssembly, owner))
                    {
                        yield return $"{owner.FullName}.{member} exposes {candidate.FullName ?? candidate.Name}";
                    }
                }
            }
        }
    }

    private static IEnumerable<(string Member, Type Referenced)> SurfaceTypes(Type owner)
    {
        if (owner.BaseType is { } baseType)
        {
            yield return ("<base>", baseType);
        }

        foreach (var implemented in owner.GetInterfaces())
        {
            yield return ("<interface>", implemented);
        }

        const BindingFlags declaredPublic =
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (var field in owner.GetFields(declaredPublic))
        {
            yield return (field.Name, field.FieldType);
        }

        foreach (var property in owner.GetProperties(declaredPublic))
        {
            yield return (property.Name, property.PropertyType);
        }

        foreach (var eventInfo in owner.GetEvents(declaredPublic))
        {
            if (eventInfo.EventHandlerType is { } handlerType)
            {
                yield return (eventInfo.Name, handlerType);
            }
        }

        foreach (var constructor in owner.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
        {
            foreach (var parameter in constructor.GetParameters())
            {
                yield return ($"ctor({parameter.Name})", parameter.ParameterType);
            }
        }

        foreach (var method in owner.GetMethods(declaredPublic))
        {
            yield return ($"{method.Name}<return>", method.ReturnType);
            foreach (var parameter in method.GetParameters())
            {
                yield return ($"{method.Name}({parameter.Name})", parameter.ParameterType);
            }

            foreach (var genericArgument in method.GetGenericArguments())
            {
                yield return ($"{method.Name}<T>", genericArgument);
            }
        }
    }

    private static IEnumerable<Type> Expand(Type root)
    {
        var seen = new HashSet<Type>();
        var pending = new Stack<Type>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!seen.Add(current))
            {
                continue;
            }

            yield return current;

            if (current.IsGenericParameter)
            {
                foreach (var constraint in current.GetGenericParameterConstraints())
                {
                    pending.Push(constraint);
                }

                continue;
            }

            if (current.HasElementType && current.GetElementType() is { } element)
            {
                pending.Push(element);
            }

            if (current.IsGenericType)
            {
                foreach (var argument in current.GetGenericArguments())
                {
                    pending.Push(argument);
                }
            }
        }
    }

    private static bool IsForbiddenSurfaceType(Type type, Assembly coreAssembly, Type owner)
    {
        if (type.IsGenericParameter)
        {
            return false;
        }

        var fullName = type.FullName ?? type.Name;
        if (fullName.StartsWith("Microsoft.ML.OnnxRuntime", StringComparison.Ordinal) ||
            fullName.StartsWith("Avalonia", StringComparison.Ordinal) ||
            fullName.StartsWith("Processing.NDI", StringComparison.Ordinal) ||
            type.Name.Contains("InferenceSession", StringComparison.Ordinal) ||
            type.Name.Contains("NdiLib", StringComparison.Ordinal))
        {
            return true;
        }

        if (type.Assembly == coreAssembly && !type.IsVisible)
        {
            return true;
        }

        if (type == typeof(ICameraTransport) ||
            type == typeof(ViscaCameraTransport) ||
            type.Name.Contains("Transport", StringComparison.Ordinal) ||
            fullName == "ShoresVid.Core.Actuation.FollowSteer")
        {
            return true;
        }

        if (fullName.StartsWith("ShoresVid.Core.Cameras.Visca", StringComparison.Ordinal) &&
            type != typeof(ViscaCameraOptions))
        {
            return true;
        }

        var ownerNamespace = owner.Namespace ?? string.Empty;
        if (type.Name.StartsWith("Ndi", StringComparison.Ordinal) &&
            !ownerNamespace.StartsWith("ShoresVid.Core.Previews", StringComparison.Ordinal))
        {
            return true;
        }

        if ((ownerNamespace is "ShoresVid.Core.Follow" or "ShoresVid.Core.Perception") &&
            fullName.StartsWith("ShoresVid.Core.Cameras.Visca", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private sealed class LeakyPublicSurface
    {
        public InferenceSession? Session { get; set; }

        public ICameraTransport? Transport { get; set; }

        public ShoresVid.Core.Previews.NdiRuntime? NdiRuntime { get; set; }
    }

    private static string TypeName(Type type) =>
        type.IsGenericType
            ? $"{type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]}" +
              $"<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>"
            : type.Name;

    [Fact]
    public void A_new_camera_command_kind_cannot_be_derived_outside_the_guard_module()
    {
        // The concrete command records are public, but CameraCommand's only instance constructor
        // is internal, so no other assembly can derive a new command kind that skips the policy.
        Assert.Empty(typeof(CameraCommand).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.True(typeof(CameraCommand).IsAbstract);
    }
}
