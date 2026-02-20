import { useState } from "react";

const files = [
  { path: "LanTransfer.csproj", folder: "" },
  { path: "App.xaml", folder: "" },
  { path: "App.xaml.cs", folder: "" },
  { path: "Models/User.cs", folder: "Models" },
  { path: "Protocol/MessageModels.cs", folder: "Protocol" },
  { path: "Utils/ChecksumHelper.cs", folder: "Utils" },
  { path: "Networking/DiscoveryService.cs", folder: "Networking" },
  { path: "Networking/ControlService.cs", folder: "Networking" },
  { path: "Networking/TransferService.cs", folder: "Networking" },
  { path: "ViewModels/MainViewModel.cs", folder: "ViewModels" },
  { path: "Views/MainWindow.xaml", folder: "Views" },
  { path: "Views/MainWindow.xaml.cs", folder: "Views" },
  { path: "Views/IncomingTransferDialog.xaml", folder: "Views" },
  { path: "Views/IncomingTransferDialog.xaml.cs", folder: "Views" },
  { path: "README.md", folder: "" },
];

const folders = ["", "Models", "Protocol", "Utils", "Networking", "ViewModels", "Views"];

const Index = () => {
  const [expanded, setExpanded] = useState<Record<string, boolean>>(
    Object.fromEntries(folders.map((f) => [f, true]))
  );

  const toggle = (folder: string) =>
    setExpanded((prev) => ({ ...prev, [folder]: !prev[folder] }));

  return (
    <div className="min-h-screen bg-background text-foreground p-8 max-w-3xl mx-auto">
      <h1 className="text-3xl font-bold mb-2">🖧 LAN File Transfer</h1>
      <p className="text-muted-foreground mb-1">
        Complete C# / .NET 8 / WPF source code — ready to copy into Visual Studio.
      </p>
      <p className="text-sm text-muted-foreground mb-6">
        All files are located under{" "}
        <code className="bg-muted px-1.5 py-0.5 rounded text-xs">
          src/lan-transfer-source/
        </code>{" "}
        in this project. Open each file in the editor panel to copy its contents.
      </p>

      <div className="border border-border rounded-lg overflow-hidden">
        <div className="bg-muted px-4 py-2 text-sm font-semibold border-b border-border">
          LanTransfer/
        </div>
        {folders.map((folder) => {
          const folderFiles = files.filter((f) => f.folder === folder);
          if (folderFiles.length === 0) return null;
          const isRoot = folder === "";
          return (
            <div key={folder}>
              {!isRoot && (
                <button
                  onClick={() => toggle(folder)}
                  className="w-full text-left px-4 py-1.5 text-sm font-medium bg-muted/50 hover:bg-muted border-b border-border flex items-center gap-2"
                >
                  <span className="text-xs">{expanded[folder] ? "▼" : "▶"}</span>
                  📁 {folder}/
                </button>
              )}
              {(isRoot || expanded[folder]) &&
                folderFiles.map((file) => (
                  <div
                    key={file.path}
                    className="px-4 py-1.5 text-sm border-b border-border last:border-0 hover:bg-accent/50 flex items-center gap-2"
                    style={{ paddingLeft: isRoot ? 16 : 32 }}
                  >
                    <span className="text-muted-foreground">
                      {file.path.endsWith(".cs")
                        ? "🟪"
                        : file.path.endsWith(".xaml")
                        ? "🟦"
                        : file.path.endsWith(".csproj")
                        ? "⚙️"
                        : "📄"}
                    </span>
                    {file.path.split("/").pop()}
                  </div>
                ))}
            </div>
          );
        })}
      </div>

      <div className="mt-8 p-4 bg-muted rounded-lg text-sm space-y-2">
        <p className="font-semibold">Quick Start:</p>
        <ol className="list-decimal list-inside space-y-1 text-muted-foreground">
          <li>Create a folder called <code className="bg-background px-1 rounded">LanTransfer</code></li>
          <li>Copy each file into the matching subfolder</li>
          <li>Open <code className="bg-background px-1 rounded">LanTransfer.csproj</code> in Visual Studio 2022</li>
          <li>Press <kbd className="bg-background px-1.5 py-0.5 rounded border border-border text-xs">F5</kbd> to build & run</li>
        </ol>
      </div>
    </div>
  );
};

export default Index;
