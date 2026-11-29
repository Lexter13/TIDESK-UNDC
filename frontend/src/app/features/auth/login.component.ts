import { Component, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="login-split-layout">
      <!-- PANEL IZQUIERDO: Identidad Institucional UNDC (#06285C / #001C45) -->
      <aside class="login-brand-panel" aria-label="Identidad Institucional Universidad Nacional de Cañete">
        <div class="login-brand-header">
          <svg class="undc-shield-badge" viewBox="0 0 100 116" fill="none" xmlns="http://www.w3.org/2000/svg" role="img" aria-label="Escudo Oficial Universidad Nacional de Cañete">
            <path d="M50 4L92 20V54C92 82.5 73.5 103.5 50 112C26.5 103.5 8 82.5 8 54V20L50 4Z" fill="#001C45" stroke="#FFD21E" stroke-width="4.5"/>
            <path d="M50 13L83 25.5V53C83 76 68.5 93 50 101C31.5 93 17 76 17 53V25.5L50 13Z" fill="#06285C" stroke="#FFD21E" stroke-width="2"/>
            <circle cx="50" cy="44" r="14" fill="#FFD21E"/>
            <path d="M32 76C38 69 62 69 68 76" stroke="#FFD21E" stroke-width="4" stroke-linecap="round"/>
            <text x="50" y="49" text-anchor="middle" fill="#001C45" font-family="Inter, sans-serif" font-weight="900" font-size="12">UNDC</text>
          </svg>
          <div class="brand-title-group">
            <div class="tidesk-brand-name">TIDESK <span class="accent-dot"></span></div>
            <div class="brand-subtitle">Mesa de Ayuda Universitaria</div>
            <div class="brand-university">Universidad Nacional de Cañete</div>
          </div>
        </div>

        <div class="login-hero-copy">
          <h1>Tu mesa de ayuda universitaria, <span class="highlight-yellow">en un solo lugar</span></h1>
          <p>
            Plataforma oficial para el registro, clasificación, asignación, seguimiento y resolución
            trazable de incidencias y requerimientos tecnológicos de nuestra comunidad universitaria.
          </p>

          <div class="login-pillars">
            <div class="login-pillar-card">
              <strong>Atención Centralizada</strong>
              <span>Códigos únicos y seguimiento cronológico en línea</span>
            </div>
            <div class="login-pillar-card">
              <strong>Control de SLA</strong>
              <span>Supervisión de tiempos de respuesta y resolución</span>
            </div>
          </div>
        </div>

        <footer class="login-brand-footer">
          <span>Universidad Nacional de Cañete — UNDC</span>
          <span>Zona horaria: America/Lima</span>
        </footer>
      </aside>

      <!-- PANEL DERECHO: Tarjeta Blanca Centrada sobre #F4F7FB -->
      <main class="login-form-panel">
        <div class="login-card">
          <ng-container [ngSwitch]="activeMode">

            <!-- MODO 1: INICIO DE SESIÓN -->
            <div *ngSwitchCase="'login'">
              <h2>Bienvenido a TIDESK</h2>
              <p class="login-lead">Ingrese con su cuenta de correo institucional verificada.</p>

              <div *ngIf="errorMessage" class="alert-box alert-danger" role="alert">{{ errorMessage }}</div>
              <div *ngIf="successMessage" class="alert-box alert-success" role="status">{{ successMessage }}</div>

              <form (ngSubmit)="onSubmitLogin()" novalidate>
                <div class="form-group">
                  <label class="form-label" for="login-email">Correo institucional</label>
                  <input
                    id="login-email"
                    type="email"
                    name="email"
                    class="form-control"
                    placeholder="usuario@undc.edu.pe"
                    [(ngModel)]="email"
                    required
                    autocomplete="username" />
                </div>

                <div class="form-group">
                  <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom:6px;">
                    <label class="form-label" for="login-password" style="margin-bottom:0;">Contraseña</label>
                    <button type="button" class="link-btn" (click)="switchMode('recover')">¿Olvidó su contraseña?</button>
                  </div>
                  <div style="position:relative;">
                    <input
                      id="login-password"
                      [type]="showPassword ? 'text' : 'password'"
                      name="password"
                      class="form-control"
                      placeholder="Ingrese su contraseña"
                      [(ngModel)]="password"
                      required
                      autocomplete="current-password" />
                    <button
                      type="button"
                      (click)="showPassword = !showPassword"
                      style="position:absolute; right:10px; top:8px; background:none; border:none; color:#475569; font-size:12px; font-weight:600; cursor:pointer;">
                      {{ showPassword ? 'Ocultar' : 'Mostrar' }}
                    </button>
                  </div>
                </div>

                <button type="submit" class="btn btn-primary" style="width:100%; margin-top:8px;" [disabled]="loading">
                  {{ loading ? 'Verificando acceso...' : 'Iniciar sesión en TIDESK' }}
                </button>
              </form>

              <div style="margin-top:22px; padding-top:16px; border-top:1px solid #E2E8F0; text-align:center; font-size:13px;">
                ¿Es integrante de la universidad y aún no tiene cuenta?
                <button type="button" class="link-btn" (click)="switchMode('register')">Registrarse con correo institucional</button>
              </div>
            </div>

            <!-- MODO 2: REGISTRO DE SOLICITANTE -->
            <div *ngSwitchCase="'register'">
              <h2>Registro Institucional</h2>
              <p class="login-lead">Exclusivo para integrantes autorizados con correo &#64;undc.edu.pe</p>

              <div *ngIf="errorMessage" class="alert-box alert-danger">{{ errorMessage }}</div>

              <form (ngSubmit)="onSubmitRegister()" novalidate>
                <div class="form-group">
                  <label class="form-label">Nombres y apellidos completos</label>
                  <input type="text" name="fullName" class="form-control" [(ngModel)]="regFullName" required />
                </div>
                <div class="form-group">
                  <label class="form-label">Correo institucional</label>
                  <input type="email" name="regEmail" class="form-control" placeholder="nombre@undc.edu.pe" [(ngModel)]="regEmail" required />
                </div>
                <div class="form-group">
                  <label class="form-label">Facultad, Escuela u Oficina</label>
                  <input type="text" name="dept" class="form-control" [(ngModel)]="regDepartment" required />
                </div>
                <div class="form-group">
                  <label class="form-label">Contraseña segura (mín. 10 caracteres)</label>
                  <input type="password" name="regPassword" class="form-control" [(ngModel)]="regPassword" required />
                </div>
                <button type="submit" class="btn btn-primary" style="width:100%;">Registrar cuenta y verificar correo</button>
              </form>

              <div style="margin-top:16px; text-align:center;">
                <button type="button" class="link-btn" (click)="switchMode('login')">Volver al inicio de sesión</button>
              </div>
            </div>

            <!-- MODO 3: VERIFICACIÓN DE CORREO -->
            <div *ngSwitchCase="'verify'">
              <h2>Verificación de Correo</h2>
              <p class="login-lead">Ingrese el código de verificación enviado a su correo institucional.</p>
              <form (ngSubmit)="onSubmitVerify()">
                <div class="form-group">
                  <label class="form-label">Correo institucional</label>
                  <input type="email" name="verEmail" class="form-control" [(ngModel)]="regEmail" required />
                </div>
                <div class="form-group">
                  <label class="form-label">Código de verificación</label>
                  <input type="text" name="verCode" class="form-control" [(ngModel)]="verificationCode" required />
                </div>
                <button type="submit" class="btn btn-primary" style="width:100%;">Confirmar correo institucional</button>
              </form>
            </div>

            <!-- MODO 4: RECUPERACIÓN DE CONTRASEÑA -->
            <div *ngSwitchCase="'recover'">
              <h2>Recuperar Contraseña</h2>
              <p class="login-lead">Ingrese su correo institucional para recibir un enlace/código temporal.</p>
              <div class="form-group">
                <label class="form-label">Correo institucional</label>
                <input type="email" name="recEmail" class="form-control" [(ngModel)]="email" />
              </div>
              <button type="button" class="btn btn-primary" style="width:100%;" (click)="onRequestRecovery()">Enviar instrucciones de recuperación</button>
              <div style="margin-top:16px; text-align:center;">
                <button type="button" class="link-btn" (click)="switchMode('login')">Volver al inicio de sesión</button>
              </div>
            </div>

          </ng-container>
        </div>
      </main>
    </div>
  `
})
export class LoginComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  activeMode: 'login' | 'register' | 'verify' | 'recover' = 'login';
  email = '';
  password = '';
  showPassword = false;
  loading = false;
  errorMessage = '';
  successMessage = '';

  regFullName = '';
  regEmail = '';
  regDepartment = '';
  regPassword = '';
  verificationCode = '';

  switchMode(mode: 'login' | 'register' | 'verify' | 'recover'): void {
    this.activeMode = mode;
    this.errorMessage = '';
    this.successMessage = '';
  }

  onSubmitLogin(): void {
    this.errorMessage = '';
    if (!this.email || !this.password) {
      this.errorMessage = 'Ingrese su correo institucional y contraseña.';
      return;
    }
    this.loading = true;
    this.auth.login(this.email, this.password).subscribe({
      next: (session) => {
        this.loading = false;
        this.router.navigate([session.role === 'solicitante' ? '/solicitante' : '/soporte']);
      },
      error: (err) => {
        this.loading = false;
        this.errorMessage = err?.error?.message || 'Credenciales inválidas. Verifique su correo institucional y contraseña.';
      }
    });
  }

  onSubmitRegister(): void {
    this.errorMessage = '';
    this.auth.register({
      fullName: this.regFullName,
      email: this.regEmail,
      departmentOrFaculty: this.regDepartment,
      password: this.regPassword
    }).subscribe({
      next: (res) => {
        this.successMessage = res.message;
        this.activeMode = 'verify';
      },
      error: (err) => {
        this.errorMessage = err?.error?.message || 'No se pudo completar el registro.';
      }
    });
  }

  onSubmitVerify(): void {
    this.auth.verifyEmail(this.regEmail, this.verificationCode).subscribe({
      next: (res) => {
        this.successMessage = res.message;
        this.email = this.regEmail;
        this.activeMode = 'login';
      },
      error: (err) => {
        this.errorMessage = err?.error?.message || 'Código de verificación inválido.';
      }
    });
  }

  onRequestRecovery(): void {
    this.successMessage = 'Si el correo institucional se encuentra activo, se ha enviado un código temporal de recuperación.';
    this.activeMode = 'login';
  }
}
