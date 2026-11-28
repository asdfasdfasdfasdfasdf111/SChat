// net48 上没有 System.Runtime.CompilerServices.IsExternalInit，
// 而 Models.cs 用了 record（C# 9 语法糖，编译期需要这个标记类）。补一个空壳就能编。
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
