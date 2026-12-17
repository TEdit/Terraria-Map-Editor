// Android runs as a single-view Activity without desktop multi-window APIs.
// These aliases let linked desktop views and dialogs compile unmodified against ModalOverlayHost.
global using Window = TEdit5.Platform.AndroidWindow;
global using TopLevel = TEdit5.Platform.AndroidTopLevel;
global using WindowClosingEventArgs = TEdit5.Platform.AndroidClosingEventArgs;
