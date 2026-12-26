// Writes openapi.json next to package.json without starting an HTTP listener.
import { NestFactory } from '@nestjs/core';
import { NestExpressApplication } from '@nestjs/platform-express';
import { writeFileSync } from 'fs';
import { join } from 'path';
import { AppModule } from '../src/app.module';
import { buildOpenApi } from '../src/main';

// Read lazily by the TypeORM factory, so setting it here (after imports) still applies.
process.env.DB_PATH = ':memory:';

async function main() {
  const app = await NestFactory.create<NestExpressApplication>(AppModule, {
    logger: false,
  });
  const doc = buildOpenApi(app);
  writeFileSync(
    join(__dirname, '..', 'openapi.json'),
    JSON.stringify(doc, null, 2) + '\n',
  );
  await app.close();
  console.log(`openapi.json written (${Object.keys(doc.paths).length} paths)`);
}
void main();
