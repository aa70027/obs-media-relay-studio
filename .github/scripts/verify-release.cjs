'use strict';
const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
function verify(root = '.') {
const local = relative => path.join(root, relative);
const manifest = JSON.parse(fs.readFileSync(local('release-upload/latest.json'), 'utf8'));
if (!/^\d+\.\d+\.\d+$/.test(manifest.version) ||
    manifest.filename !== `ZRMM-Studio-${manifest.version}-Setup.exe` ||
    !/^[a-f0-9]{64}$/.test(manifest.sha256)) throw new Error('Invalid release manifest');
const xml = fs.readFileSync(local('windows/UpdatePublicKey.xml'), 'utf8');
const field = name => {
  const found = xml.match(new RegExp(`<${name}>([^<]+)</${name}>`));
  if (!found) throw new Error('Invalid publisher public key');
  return Buffer.from(found[1], 'base64').toString('base64url');
};
const key = crypto.createPublicKey({key: {kty:'RSA', n:field('Modulus'), e:field('Exponent')}, format:'jwk'});
const signed = `${manifest.version}\n${manifest.filename}\n${manifest.sha256}`;
if (!crypto.verify('sha256', Buffer.from(signed), key, Buffer.from(manifest.signature, 'base64')))
  throw new Error('Publisher signature failed');
const parts = JSON.parse(fs.readFileSync(local('release-upload/parts.json'), 'utf8'));
if (!Array.isArray(parts) || !parts.length || parts.length > 256) throw new Error('Invalid upload parts');
const digest = crypto.createHash('sha256');
fs.mkdirSync(local('dist'), {recursive:true});
const output = fs.openSync(path.join(local('dist'), manifest.filename), 'wx');
let size = 0;
try {
  for (let i=0; i<parts.length; i++) {
    const part = parts[i];
    if (part.name !== `part-${String(i).padStart(3,'0')}.bin`) throw new Error('Invalid part sequence');
    const data = fs.readFileSync(path.join(local('release-upload'), part.name));
    if (crypto.createHash('sha256').update(data).digest('hex') !== part.sha256) throw new Error('Part integrity failed');
    size += data.length;
    if (size > 512*1024*1024) throw new Error('Installer too large');
    digest.update(data); fs.writeSync(output, data);
  }
} finally { fs.closeSync(output); }
if (digest.digest('hex') !== manifest.sha256) throw new Error('Installer hash failed');
fs.copyFileSync(local('release-upload/latest.json'), local('dist/latest.json'));
if (process.env.GITHUB_OUTPUT)
  fs.appendFileSync(process.env.GITHUB_OUTPUT, `version=${manifest.version}\nfilename=${manifest.filename}\n`);
console.log(`Verified publisher signature, all parts and ${size} installer bytes for ${manifest.version}`);
return manifest;
}
module.exports = verify;
if (require.main === module) verify(process.argv[2] || '.');
