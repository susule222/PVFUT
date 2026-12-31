using System;
using System.Runtime.CompilerServices;

[assembly: IgnoresAccessChecksTo("PvfCode.Models")]
[assembly: IgnoresAccessChecksTo("PvfCode.Services")]
[assembly: IgnoresAccessChecksTo("pvfUtility")]
[assembly: IgnoresAccessChecksTo("Utools")]
[assembly: IgnoresAccessChecksTo("Collections.Pooled")]

namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    internal sealed class IgnoresAccessChecksToAttribute : Attribute
    {
        public string AssemblyName { get; }
        public IgnoresAccessChecksToAttribute(string assemblyName) => AssemblyName = assemblyName;
    }
}
