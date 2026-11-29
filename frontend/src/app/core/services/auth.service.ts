import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { BehaviorSubject, Observable, tap } from 'rxjs';
import { AuthUserSession } from '../models/tidesk.models';

/**
 * Servicio de Autenticación Angular — Memoria volatil + Cookie HttpOnly
 * No almacena ningún token ni secreto en localStorage ni sessionStorage (Sección 11).
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly sessionSubject = new BehaviorSubject<AuthUserSession | null>(null);
  public readonly session$ = this.sessionSubject.asObservable();

  get currentUser(): AuthUserSession | null {
    return this.sessionSubject.value;
  }

  login(email: string, password: string): Observable<AuthUserSession> {
    return this.http.post<AuthUserSession>('/api/auth/login', { email, password }).pipe(
      tap(user => this.sessionSubject.next(user))
    );
  }

  register(payload: Record<string, unknown>): Observable<{ message: string; email: string }> {
    return this.http.post<{ message: string; email: string }>('/api/auth/register', payload);
  }

  verifyEmail(email: string, verificationCode: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>('/api/auth/verify-email', { email, verificationCode });
  }

  loadCurrentSession(): Observable<AuthUserSession> {
    return this.http.get<AuthUserSession>('/api/auth/me').pipe(
      tap(user => this.sessionSubject.next(user))
    );
  }

  logout(): Observable<{ message: string }> {
    return this.http.post<{ message: string }>('/api/auth/logout', {}).pipe(
      tap(() => this.sessionSubject.next(null))
    );
  }
}
