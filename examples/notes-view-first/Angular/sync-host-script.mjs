import { copyFile, mkdir } from "node:fs/promises";
import { fileURLToPath } from "node:url";

const source = fileURLToPath(new URL("../../../packages/dotnet/RunicArtifex.Application.Views.CsWebUi/www/rax-cswebui.js", import.meta.url));
const target = fileURLToPath(new URL("./public/rax-views.js", import.meta.url));
await mkdir(fileURLToPath(new URL("./public/", import.meta.url)), { recursive: true });
await copyFile(source, target);
