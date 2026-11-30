import commonjs from "@rollup/plugin-commonjs";
import nodeResolve from "@rollup/plugin-node-resolve";
import terser from "@rollup/plugin-terser";
import typescript from "@rollup/plugin-typescript";

const isWatching = !!process.env.ROLLUP_WATCH;

/**
 * Emits bin/package.json so Node.js loads the ESM bundle as a module.
 * The packaged plugin has no other package.json above bin/.
 */
const emitModulePackageJson = {
  name: "emit-module-package-json",
  generateBundle() {
    this.emitFile({ type: "asset", fileName: "package.json", source: JSON.stringify({ type: "module" }, null, 2) + "\n" });
  },
};

const sdPlugin = "com.xurudragon.xuruvoip.sdPlugin";

/** @type {import('rollup').RollupOptions} */
const config = {
  input: "src/plugin.ts",
  output: {
    file: `${sdPlugin}/bin/plugin.js`,
    format: "esm",
    sourcemap: isWatching,
    sourcemapExcludeSources: true,
  },
  plugins: [
    typescript({
      mapRoot: isWatching ? "." : undefined,
    }),
    nodeResolve({
      browser: false,
      exportConditions: ["node"],
      preferBuiltins: true,
    }),
    commonjs(),
    emitModulePackageJson,
    !isWatching && terser(),
  ],
};

export default config;
