// A proxy that refuses and logs every connection, so the CLI under test reaches nothing but this machine.
import http from 'node:http';
import fs from 'node:fs';
export function startDenyProxy(logFile) {
  const log = (s) => fs.appendFileSync(logFile, new Date().toISOString() + ' ' + s + '\n');
  const server = http.createServer((req, res) => { log(`${req.method} ${req.url.split('?')[0]}`); res.writeHead(403); res.end(); });
  server.on('connect', (req, socket) => { log(`CONNECT ${req.url}`); socket.on('error', () => {}); socket.end('HTTP/1.1 403 Forbidden\r\n\r\n'); });
  return new Promise((done) => server.listen(0, '127.0.0.1', () => done({ port: server.address().port, close: () => server.close() })));
}
