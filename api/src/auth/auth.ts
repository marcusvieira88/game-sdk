import {
  CanActivate,
  createParamDecorator,
  ExecutionContext,
  Injectable,
  UnauthorizedException,
} from '@nestjs/common';
import { JwtService } from '@nestjs/jwt';
import { Request } from 'express';

/** What a session token carries. */
export interface SessionClaims {
  /** Install id. */
  sub: string;
  appId: string;
  userId?: string | null;
}

export type SessionRequest = Request & { session?: SessionClaims };

/** Requires `Authorization: Bearer <sessionToken>` obtained from POST /v1/init. */
@Injectable()
export class SessionGuard implements CanActivate {
  constructor(private readonly jwt: JwtService) {}

  async canActivate(ctx: ExecutionContext): Promise<boolean> {
    const req = ctx.switchToHttp().getRequest<SessionRequest>();
    const header = req.headers.authorization ?? '';
    const [scheme, token] = header.split(' ');
    if (scheme !== 'Bearer' || !token)
      throw new UnauthorizedException('Missing session token');
    try {
      req.session = await this.jwt.verifyAsync<SessionClaims>(token);
      return true;
    } catch {
      throw new UnauthorizedException('Invalid or expired session token');
    }
  }
}

/** Injects the verified session claims into a controller method. */
export const Session = createParamDecorator(
  (_: unknown, ctx: ExecutionContext): SessionClaims => {
    const req = ctx.switchToHttp().getRequest<SessionRequest>();
    return req.session as SessionClaims;
  },
);
