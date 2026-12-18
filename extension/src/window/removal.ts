import * as fs from 'fs';
import * as path from 'path';
import { isRecord } from '../util/guards';

/**
 * Whether VS Code has removed every installed copy of the extension.
 * VS Code lists the folders it removes in `.obsolete` in the extensions folder. An update marks only the old version's folder there, so the new version's folder is still live.
 */
export function allCopiesRemoved(folders: readonly string[], obsolete: string, extensionId: string): boolean {
  const prefix = `${extensionId.toLowerCase()}-`;
  const copies = folders.filter((folder) => folder.toLowerCase().startsWith(prefix));
  if (copies.length === 0) {
    return false;
  }
  try {
    const removed: unknown = JSON.parse(obsolete);
    return isRecord(removed) && copies.every((folder) => removed[folder] === true);
  } catch {
    return false;
  }
}

/** Reads the extensions folder that holds `extensionPath` and tells whether VS Code has removed every copy of the extension. */
export function uninstalledOnDisk(extensionPath: string, extensionId: string): boolean {
  const root = path.dirname(extensionPath);
  try {
    return allCopiesRemoved(fs.readdirSync(root), fs.readFileSync(path.join(root, '.obsolete'), 'utf8'), extensionId);
  } catch {
    return false;
  }
}
