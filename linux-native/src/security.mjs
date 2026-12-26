import net from 'node:net';
import dns from 'node:dns/promises';

export const MAX_MESSAGE = 4 * 1024 * 1024;
const roots = ['aq.com', 'battleon.com', 'artix.com'];
export function trustedGameHost(host) {
  const value = String(host ?? '').trim().replace(/\.$/, '').toLowerCase();
  return roots.some(root => value === root || value.endsWith(`.${root}`));
}
export function publicAddress(address) {
  const kind = net.isIP(address);
  if (kind === 4) {
    const [a,b,c] = address.split('.').map(Number);
    return !(a === 0 || a === 10 || a === 127 || a >= 224 || a === 169 && b === 254 ||
      a === 172 && b >= 16 && b <= 31 || a === 192 && b === 168 ||
      a === 100 && b >= 64 && b <= 127 || a === 198 && (b === 18 || b === 19) ||
      a === 192 && b === 0 || a === 192 && b === 0 && c === 2 ||
      a === 198 && b === 51 && c === 100 || a === 203 && b === 0 && c === 113);
  }
  // Globally routed IPv6 unicast only; IPv4-mapped and local addresses fail closed.
  return kind === 6 && /^[23][0-9a-f]{3}:/i.test(address);
}
export async function resolvePublic(host, lookup = dns.lookup) {
  if (net.isIP(host)) {
    if (!publicAddress(host)) throw new Error('Game endpoint is not public.');
    return { address: host, family: net.isIP(host) };
  }
  if (!trustedGameHost(host)) throw new Error('Game endpoint host is not trusted.');
  const addresses = await lookup(host, { all: true, verbatim: true });
  if (!addresses.length || addresses.some(item => !publicAddress(item.address)))
    throw new Error('Game endpoint resolves to a non-public address.');
  return addresses[0];
}

export class ServerMap {
  #endpoints = new Map();
  rewrite(input) {
    if (typeof input !== 'string' || input.length > MAX_MESSAGE) throw new Error('Invalid server response.');
    if (!input.trim().startsWith('{')) return input;
    const packet = JSON.parse(input);
    if (!Array.isArray(packet.servers)) return input;
    if (packet.servers.length > 64) throw new Error('Too many game endpoints.');
    const next = new Map();
    packet.servers.forEach((server, index) => {
      const host = typeof server.sIP==='string'?server.sIP.trim().replace(/\.$/,''):server.sIP;
      const port = typeof server.iPort==='string'&&/^\d{1,5}$/.test(server.iPort)?Number(server.iPort):server.iPort;
      if (typeof host !== 'string' || host.length > 255 ||
        !(net.isIP(host) ? publicAddress(host) : trustedGameHost(host)) ||
        !Number.isInteger(port) || port < 1 || port > 65535) throw new Error('Invalid game endpoint.');
      next.set(index, { host, port });
      server.RealAddress = host; server.RealPort = port;
      server.sIP = '127.0.0.1'; server.iPort = 41000 + index;
    });
    this.#endpoints = next;
    return JSON.stringify(packet);
  }
  endpoint(slot) { return this.#endpoints.get(slot); }
  clear() { this.#endpoints.clear(); }
}
