// Builds the phone app (www/) and the two small browser bundles the PC app uses.
import * as esbuild from "esbuild";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const ui = path.join(here, "..", "ui");
const common = { bundle: true, minify: true, format: "iife", target: ["es2020"], legalComments: "none", logLevel: "warning" };

await esbuild.build({ ...common, entryPoints: [path.join(here, "src", "app.js")], outfile: path.join(here, "www", "app.js") });
await esbuild.build({ ...common, entryPoints: [path.join(here, "src", "pc-login.js")], outfile: path.join(ui, "vendor", "firebase-login.js") });
await esbuild.build({ ...common, entryPoints: [path.join(here, "src", "qr-entry.js")], outfile: path.join(ui, "vendor", "qrcode.js") });
await esbuild.build({ ...common, entryPoints: [path.join(here, "src", "bridge.js")], outfile: path.join(here, "www", "bridge.js") });

// the PC app's own screens, so the phone can do everything the PC app can (bridge.js connects them to the PC)
const pcDir = path.join(here, "www", "pc");
fs.rmSync(pcDir, { recursive: true, force: true });
fs.cpSync(ui, pcDir, { recursive: true, filter: (src) => !/remote-login\.html$|firebase-login\.js$/.test(src) });
const pcHtml = path.join(pcDir, "index.html");
fs.writeFileSync(pcHtml, fs.readFileSync(pcHtml, "utf8").replace('<script type="module" src="js/main.js"></script>', '<script src="../bridge.js"></script>\n  <script type="module" src="js/main.js"></script>'));

for (const f of ["vendor/vue.global.prod.js", "fonts/Nunito.woff2", "fonts/PixelifySans.woff2", "fonts/JetBrainsMono.woff2"])
  fs.copyFileSync(path.join(ui, f), path.join(here, "www", path.basename(f) === "vue.global.prod.js" ? "vue.global.prod.js" : f));
fs.copyFileSync(path.join(ui, "app.png"), path.join(here, "www", "logo.png"));
for (const f of ["www/app.js", "../ui/vendor/firebase-login.js", "../ui/vendor/qrcode.js"])
  console.log(f.padEnd(32), (fs.statSync(path.join(here, f)).size / 1024).toFixed(0) + " KB");
