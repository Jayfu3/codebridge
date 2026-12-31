// UseWPF changes the WindowsDesktop implicit-using set and drops System.IO.
// The app still uses File/Path/MemoryStream throughout, so restore it here.
global using System.IO;
