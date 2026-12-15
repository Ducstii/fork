// WeaverTypes names this attribute for Editor assemblies. UnityEditor.dll is
// not part of a player, and outside Unity there are no Editor assemblies to
// weave, so a stand-in is enough to compile.
using System;

namespace UnityEditor
{
    class InitializeOnLoadMethodAttribute : Attribute {}
}
