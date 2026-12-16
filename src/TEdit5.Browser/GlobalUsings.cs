// A browser page has one top level and no native windows, file paths or processes. These aliases bind the
// shared desktop sources to in-page replacements. An alias wins over a type imported by a namespace using.
global using Window = TEdit5.Platform.BrowserWindow;
global using TopLevel = TEdit5.Platform.BrowserTopLevel;
global using WindowClosingEventArgs = TEdit5.Platform.BrowserClosingEventArgs;
global using IStorageFile = TEdit5.Platform.BrowserFile;
global using IStorageFolder = TEdit5.Platform.BrowserFolder;
global using Process = TEdit5.Platform.BrowserProcess;
global using ProcessStartInfo = TEdit5.Platform.BrowserStartInfo;
// The browser runtime does not include Brotli.
global using BrotliStream = TEdit5.Platform.ManagedBrotliStream;
global using FilePickerOpenOptions = TEdit5.Platform.BrowserOpenOptions;
global using FilePickerSaveOptions = TEdit5.Platform.BrowserSaveOptions;
global using FolderPickerOpenOptions = TEdit5.Platform.BrowserFolderOptions;
global using FilePickerFileType = TEdit5.Platform.BrowserFileType;
global using FilePickerFileTypes = TEdit5.Platform.BrowserFileTypes;
global using Page = TEdit5.Platform.Page;
