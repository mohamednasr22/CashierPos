// Explicit global usings. The WPF markup-compile step builds a temporary "_wpftmp"
// project that does not always inherit ImplicitUsings, which made System.IO and
// System.Net.Http symbols (Path, Directory, HttpClient, HttpRequestException…)
// unresolvable during XAML compilation. Declaring them here fixes both builds.
global using System.IO;
global using System.Net.Http;
