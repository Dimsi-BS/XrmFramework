// Copyright (c) Christophe Gondouin (CGO Conseils). All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace XrmFramework.RemoteDebugger.Client
{
    /// <summary>
    ///     Makes a .NET Framework plugin assembly resolvable by a .NET runner, and resolves the type
    ///     Dataverse asked for out of it - see <see cref="ResolvePluginType" />.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A .NET Framework runner needs none of this: it project-references the Plugins project,
    ///         so the assembly sits in its own output directory and the CLR finds it unaided. A .NET
    ///         runner cannot project-reference a net48 project at all, so its build copies the
    ///         plugin's output into a folder of its own and points this at it.
    ///     </para>
    ///     <para>
    ///         The plugin assembly itself stays net462/net48 - it is the one that gets deployed, and
    ///         debugging a different build would defeat the purpose. A .NET-modern runtime loads and
    ///         runs it because mscorlib and friends redirect to the facades, the same property the
    ///         plugin inventory host has relied on since deployment started working off Windows.
    ///     </para>
    ///     <para>
    ///         Nothing is loaded eagerly, and that is the point rather than an economy. Resolution
    ///         runs through <see cref="AppDomain.AssemblyResolve" />, which the runtime consults only
    ///         for what it could not resolve itself - so the runner's own <c>Microsoft.Xrm.Sdk</c>
    ///         always wins and the plugin's copy-local net462 one is never even offered. That matters:
    ///         two assemblies of that name in one process and the plugin would reject the
    ///         <c>IPluginExecutionContext</c> the runner hands it, a cast failure with nothing in it
    ///         to suggest why. Here it cannot arise. For the same reason a plugin directory full of
    ///         .NET Framework builds of <c>System.Memory</c>, <c>System.Text.Json</c> and the rest is
    ///         harmless: the runtime has those, so they are never asked for.
    ///     </para>
    /// </remarks>
    public static class PluginAssemblyLoader
    {
        private static readonly object Gate = new object();
        private static readonly HashSet<string> ProbeDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static string _systemActivitiesStandIn;
        private static bool _resolverInstalled;

        /// <summary>
        ///     Makes the plugin assemblies in <paramref name="directory" /> resolvable by name, along
        ///     with the dependencies sitting beside them.
        /// </summary>
        /// <param name="directory">
        ///     Directory holding a plugin assembly and its dependencies - typically the Plugins
        ///     project's build output, copied next to the runner. A relative path resolves against the
        ///     runner's own directory.
        /// </param>
        /// <param name="systemActivitiesStandIn">
        ///     Optional path to an assembly to serve in place of <c>System.Activities</c>, which does
        ///     not exist on .NET. Only needed to ENUMERATE the types of an assembly that contains
        ///     Custom Workflow Activities; resolving a plugin type never touches them, so debugging
        ///     plugins and Custom APIs needs nothing here. Running an activity is not possible on .NET
        ///     whatever is passed - see <c>WorkflowActivitySupport</c>.
        /// </param>
        /// <returns>
        ///     <see langword="true" /> when the directory was found and registered;
        ///     <see langword="false" /> when <paramref name="directory" /> is not set or does not
        ///     exist, so that the same startup code can serve a .NET Framework runner, which does not
        ///     need this and has no such folder.
        /// </returns>
        public static bool UsePluginDirectory(string directory, string systemActivitiesStandIn = null)
        {
            if (string.IsNullOrWhiteSpace(directory))
                return false;

            var fullPath = Path.IsPathRooted(directory)
                ? directory
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory ?? ".", directory);

            if (!Directory.Exists(fullPath))
                return false;

            lock (Gate)
            {
                ProbeDirectories.Add(fullPath);

                if (!string.IsNullOrWhiteSpace(systemActivitiesStandIn))
                    _systemActivitiesStandIn = systemActivitiesStandIn;

                if (!_resolverInstalled)
                {
                    AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                    _resolverInstalled = true;
                }
            }

            return true;
        }

        /// <summary>
        ///     Resolves the type Dataverse named, from the assembly-qualified name carried by an
        ///     execution context or a recorded session.
        /// </summary>
        /// <param name="assemblyQualifiedName">
        ///     The type's assembly-qualified name as the plugin sent it.
        /// </param>
        /// <returns>
        ///     The type, or <see langword="null" /> when nothing of that name is loadable here - the
        ///     ordinary case of a context for a plugin this runner does not have, which the caller
        ///     answers by returning the context unchanged.
        /// </returns>
        /// <exception cref="PlatformNotSupportedException">
        ///     When the type could not be loaded because <c>System.Activities</c> could not be - so
        ///     the type is a Custom Workflow Activity, and this runtime cannot debug it.
        /// </exception>
        /// <remarks>
        ///     <para>
        ///         <c>Version</c>, <c>PublicKeyToken</c> and <c>Culture</c> are dropped from the name:
        ///         the assembly deployed to Dataverse and the one built locally are the same code but
        ///         rarely the same version, and binding by simple name is what lets a running
        ///         environment be debugged against the working copy.
        ///     </para>
        ///     <para>
        ///         The <c>System.Activities</c> translation is the reason this is a method rather than
        ///         a <c>Type.GetType</c> call at each call site. On .NET, resolving a
        ///         <c>CodeActivity</c>-derived type reaches for <c>System.Activities</c>, finds the
        ///         copy-local REFERENCE assembly sitting beside the plugin - the runtime's own
        ///         <c>LoadFrom</c> probing finds it, after <see cref="Resolve" /> has declined, so
        ///         nothing here can intercept it - and the load throws
        ///         <c>BadImageFormatException: Reference assemblies cannot be loaded for execution</c>
        ///         out of <c>Type.GetType</c>. That exception names neither the type nor the reason,
        ///         and reads like a corrupt build rather than the one thing this runtime cannot do.
        ///     </para>
        /// </remarks>
        public static Type ResolvePluginType(string assemblyQualifiedName)
        {
            if (string.IsNullOrWhiteSpace(assemblyQualifiedName))
                return null;

            var typeName = string.Join(", ", assemblyQualifiedName
                .Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries)
                .Where(p => !p.StartsWith("Version=")
                            && !p.StartsWith("PublicKeyToken=")
                            && !p.StartsWith("Culture=")));

            try
            {
                return Type.GetType(typeName);
            }
            catch (Exception e) when (IsSystemActivities(e))
            {
                throw WorkflowActivitySupport.CannotLoad(typeName, e);
            }
        }

        /// <summary>
        ///     Whether <paramref name="exception" />, or anything it wraps, is a load failure for
        ///     <c>System.Activities</c>.
        /// </summary>
        /// <remarks>
        ///     Walks the chain because <c>Type.GetType</c> wraps the inner load failure, and reads the
        ///     file name rather than the message, which is localised.
        /// </remarks>
        private static bool IsSystemActivities(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                var fileName =
                    (current as BadImageFormatException)?.FileName
                    ?? (current as FileNotFoundException)?.FileName
                    ?? (current as FileLoadException)?.FileName;

                // A display name ("System.Activities, Version=4.0.0.0, ..."), of which only the
                // simple name is wanted - so that System.Activities.Core, say, is not mistaken for it.
                if (fileName != null
                    && string.Equals(
                        fileName.Split(',')[0].Trim(), "System.Activities", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Resolves a plugin assembly, or one of its dependencies, from beside it.
        /// </summary>
        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            var simpleName = new AssemblyName(args.Name).Name;
            if (string.IsNullOrEmpty(simpleName))
                return null;

            if (string.Equals(simpleName, "System.Activities", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(_systemActivitiesStandIn)
                    || !File.Exists(_systemActivitiesStandIn))
                    return null;

                try
                {
                    return Assembly.LoadFrom(_systemActivitiesStandIn);
                }
                catch (BadImageFormatException)
                {
                    // A path aimed at the real System.Activities, or at any other reference assembly,
                    // instead of at a stand-in. Declining leaves the caller with
                    // ResolvePluginType's account of what a workflow activity needs, which is the
                    // answer; throwing from here would bury it.
                    return null;
                }
            }

            string[] directories;
            lock (Gate)
            {
                directories = ProbeDirectories.ToArray();
            }

            foreach (var directory in directories)
            {
                var candidate = Path.Combine(directory, simpleName + ".dll");
                if (!File.Exists(candidate))
                    continue;

                try
                {
                    return Assembly.LoadFrom(candidate);
                }
                catch (BadImageFormatException)
                {
                    // A copy-local REFERENCE assembly - the System.Activities beside a plugin that
                    // has workflow activities is one. Unloadable by design, and not an error here.
                    return null;
                }
            }

            return null;
        }
    }
}
