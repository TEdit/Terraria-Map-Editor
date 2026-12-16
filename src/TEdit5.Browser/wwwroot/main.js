import { dotnet } from "./_framework/dotnet.js";
import { fail } from "./tedit.js";

const progress = document.querySelector("#splash progress");
let language = "";
try { language = localStorage.getItem("tedit.language") ?? ""; } catch { /* Storage can be disabled. */ }
language ||= navigator.language || "en";

try {
  const { getConfig, runMain } = await dotnet
    .withApplicationCulture(language)
    // English is the neutral resource set. Other languages live in satellite assemblies.
    .withConfig({ loadAllSatelliteResources: !language.toLowerCase().startsWith("en") })
    .withModuleConfig({
      onDownloadResourceProgress: (loaded, total) => {
        progress.max = total;
        progress.value = loaded;
      }
    })
    .create();
  await runMain(getConfig().mainAssemblyName, []);
} catch (error) {
  console.error(error);
  fail(String(error?.message ?? error));
}
