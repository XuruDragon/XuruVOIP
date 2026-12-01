const test = require('node:test');
const assert = require('node:assert');
const fs = require('node:fs');
const path = require('node:path');

const PLUGIN_DIR = path.resolve(__dirname, '../com.xurudragon.xuruvoip.sdPlugin');
const MANIFEST_PATH = path.join(PLUGIN_DIR, 'manifest.json');

test('Stream Deck Plugin Manifest Validation', async (t) => {
    // 1. Ensure manifest.json exists
    await t.test('manifest.json file exists', () => {
        assert.ok(fs.existsSync(MANIFEST_PATH), 'manifest.json does not exist');
    });

    // 2. Load and parse manifest
    let manifest;
    await t.test('manifest.json is valid JSON', () => {
        const content = fs.readFileSync(MANIFEST_PATH, 'utf8');
        try {
            manifest = JSON.parse(content);
        } catch (e) {
            assert.fail('Failed to parse manifest.json: ' + e.message);
        }
        assert.ok(manifest, 'Manifest is empty');
    });

    // 3. Validate root fields
    await t.test('manifest has correct metadata', () => {
        assert.strictEqual(manifest.SDKVersion, 3, 'SDKVersion must be 3');
        assert.strictEqual(manifest.Author, 'XuruDragon', 'Author must be XuruDragon');
        assert.strictEqual(manifest.CodePath, 'bin/plugin.js', 'CodePath must be bin/plugin.js');
        assert.strictEqual(manifest.Category, 'XuruVOIP Control', 'Category must be XuruVOIP Control');
        assert.strictEqual(manifest.CategoryIcon, 'icons/pluginIcon', 'CategoryIcon must be icons/pluginIcon');
        assert.ok(Array.isArray(manifest.Actions), 'Actions must be an array');
        assert.ok(manifest.Actions.length > 0, 'Actions array cannot be empty');
    });

    // 4. Validate actions and referenced assets
    await t.test('all actions have valid properties and referenced assets exist', () => {
        for (const action of manifest.Actions) {
            const uuid = action.UUID;
            assert.ok(uuid, 'Action missing UUID');
            assert.ok(uuid.startsWith('com.xurudragon.xuruvoip.action.'), 'UUID must start with com.xurudragon.xuruvoip.action.');
            assert.ok(action.Name, `Action ${uuid} missing Name`);
            assert.strictEqual(action.PropertyInspectorPath, 'pi/pi.html', `Action ${uuid} must have PropertyInspectorPath set to pi/pi.html`);

            // Verify Action main icon
            const actionIconName = action.Icon;
            assert.ok(actionIconName, `Action ${uuid} missing Icon`);
            const iconPath = path.join(PLUGIN_DIR, actionIconName + '.svg');
            assert.ok(fs.existsSync(iconPath), `Action Icon file does not exist: ${iconPath}`);

            // Verify Property Inspector files
            const piHtmlPath = path.join(PLUGIN_DIR, 'pi/pi.html');
            const piJsPath = path.join(PLUGIN_DIR, 'pi/pi.js');
            assert.ok(fs.existsSync(piHtmlPath), `Property Inspector HTML file does not exist: ${piHtmlPath}`);
            assert.ok(fs.existsSync(piJsPath), `Property Inspector JS file does not exist: ${piJsPath}`);

            // Verify States and their icons
            assert.ok(Array.isArray(action.States), `Action ${uuid} missing States array`);
            assert.ok(action.States.length > 0, `Action ${uuid} has empty States array`);

            for (let i = 0; i < action.States.length; i++) {
                const state = action.States[i];
                const imagePath = path.join(PLUGIN_DIR, state.Image + '.svg');
                assert.ok(fs.existsSync(imagePath), `Action ${uuid} State ${i} image file does not exist: ${imagePath}`);
            }
        }
    });

    // 5. Verify bin/plugin.js exists (run `npm run build` first)
    const pluginJsPath = path.join(PLUGIN_DIR, 'bin/plugin.js');
    await t.test('compiled background bin/plugin.js file exists', () => {
        assert.ok(fs.existsSync(pluginJsPath), 'bin/plugin.js background script does not exist');
    });

    // 6. The bundle must be self-contained: the packaged plugin ships without node_modules
    await t.test('bundle is an ES module that only imports Node.js built-ins', () => {
        const pkgPath = path.join(PLUGIN_DIR, 'bin/package.json');
        assert.ok(fs.existsSync(pkgPath), 'bin/package.json is missing');
        assert.strictEqual(JSON.parse(fs.readFileSync(pkgPath, 'utf8')).type, 'module', 'bin/package.json must declare "type": "module"');

        const code = fs.readFileSync(pluginJsPath, 'utf8');
        const builtins = new Set(require('node:module').builtinModules);
        // Optional native accelerators of the "ws" package, loaded inside try/catch
        const optional = new Set(['bufferutil', 'utf-8-validate']);
        const specifiers = [...code.matchAll(/(?:from\s*|import\s*\(\s*|require\s*\(\s*)["']([^"']+)["']/g)].map(m => m[1]);
        const external = specifiers.filter(s => !s.startsWith('node:') && !builtins.has(s) && !optional.has(s));
        assert.deepStrictEqual(external, [], `Bundle references unbundled modules: ${external.join(', ')}`);
    });

    // 7. Companion API requires the client header (doc/protocol.md section 4)
    await t.test('bundle identifies itself to the Companion API', () => {
        const code = fs.readFileSync(pluginJsPath, 'utf8');
        assert.ok(code.includes('X-XuruVoip-Client'), 'Requests must send the X-XuruVoip-Client header');
    });

    // 8. Two-state actions are driven by the client status, not by Stream Deck auto-toggle
    await t.test('multi-state actions disable automatic state toggling', () => {
        for (const action of manifest.Actions) {
            if ((action.States || []).length > 1) {
                assert.strictEqual(action.DisableAutomaticStates, true, `Action ${action.UUID} must set DisableAutomaticStates`);
            }
        }
    });
});

test('Stream Deck Layout Profiles Validation', async (t) => {
    const PROFILES_DIR = path.resolve(__dirname, '../profiles');
    // Device type values from the Elgato manifest schema (Profiles[].DeviceType)
    const DEVICE_TYPES = { classic: 0, mini: 1, xl: 2, plus: 7, plus_xl: 13 };
    const actionIds = new Set(JSON.parse(fs.readFileSync(MANIFEST_PATH, 'utf8')).Actions.map(a => a.UUID));

    for (const [device, deviceType] of Object.entries(DEVICE_TYPES)) {
        for (const layout of ['pilot', 'infantry', 'captain']) {
            await t.test(`${device}/${layout} profile matches the plugin manifest`, () => {
                const profilePath = path.join(PROFILES_DIR, device, `${layout}.sdProfile`, 'manifest.json');
                assert.ok(fs.existsSync(profilePath), `${profilePath} does not exist`);
                const profile = JSON.parse(fs.readFileSync(profilePath, 'utf8').replace(/^﻿/, ''));
                assert.strictEqual(profile.DeviceType, deviceType, `${device}/${layout} must use DeviceType ${deviceType}`);
                for (const key of Object.values(profile.Rooms['0'].Keys)) {
                    assert.ok(actionIds.has(key.Action), `${device}/${layout} references unknown action ${key.Action}`);
                }
            });
        }
    }

    // Voice Command Macro keys send their text to the client voice command matcher.
    // Client test StreamDeckProfileCommandTests checks that each text matches a command.
    await t.test('voice command macro keys use the commands listed in the generator', () => {
        const generator = fs.readFileSync(path.resolve(__dirname, '../generate_profiles.ps1'), 'utf8');
        const generatorCommands = new Set([...generator.matchAll(/action\.voice-command";[^\r\n]*command = "([^"]+)"/g)].map(m => m[1]));
        assert.ok(generatorCommands.size > 0, 'generate_profiles.ps1 defines no voice command keys');

        const profileCommands = new Set();
        for (const device of Object.keys(DEVICE_TYPES)) {
            for (const layout of ['pilot', 'infantry', 'captain']) {
                const profilePath = path.join(PROFILES_DIR, device, `${layout}.sdProfile`, 'manifest.json');
                const profile = JSON.parse(fs.readFileSync(profilePath, 'utf8').replace(/^﻿/, ''));
                for (const key of Object.values(profile.Rooms['0'].Keys)) {
                    if (key.Action !== 'com.xurudragon.xuruvoip.action.voice-command') continue;
                    const command = (key.Settings?.command || '').trim();
                    assert.ok(command, `${device}/${layout} has a voice command key without command text`);
                    profileCommands.add(command);
                }
            }
        }
        assert.deepStrictEqual([...profileCommands].sort(), [...generatorCommands].sort(), 'profiles and generate_profiles.ps1 disagree on voice command texts');
    });
});
