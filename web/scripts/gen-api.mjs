// Sinh kiểu TypeScript cho client API từ nguồn chuẩn contracts/openapi/*.yaml.
// Mỗi service một tệp trong src/api/generated/. Không sửa tay các tệp sinh ra.
import { execFileSync } from "node:child_process";
import { mkdirSync, readdirSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const webRoot = resolve(here, "..");
const contractsDir = resolve(webRoot, "..", "contracts", "openapi");
const outDir = resolve(webRoot, "src", "api", "generated");
const bin = resolve(webRoot, "node_modules", ".bin", "openapi-typescript");

mkdirSync(outDir, { recursive: true });

const specs = readdirSync(contractsDir)
  .filter((f) => f.endsWith(".openapi.yaml"))
  .sort();

if (specs.length === 0) {
  console.error(`Không tìm thấy tệp *.openapi.yaml trong ${contractsDir}`);
  process.exit(1);
}

const banner =
  "// TỆP SINH TỰ ĐỘNG bằng `pnpm gen:api` từ contracts/openapi/. Không sửa tay.\n";

const modules = [];
for (const file of specs) {
  const name = file.replace(".openapi.yaml", "");
  const out = join(outDir, `${name}.ts`);
  execFileSync(bin, [join(contractsDir, file), "-o", out], { stdio: "inherit" });
  modules.push(name);
}

const index =
  banner +
  modules
    .map((m) => {
      const ident = m.replace(/-([a-z])/g, (_, c) => c.toUpperCase());
      return `export type * as ${ident} from "./${m}";`;
    })
    .join("\n") +
  "\n";
writeFileSync(join(outDir, "index.ts"), index);
console.log(`Đã sinh ${modules.length} tệp kiểu vào ${outDir}`);
