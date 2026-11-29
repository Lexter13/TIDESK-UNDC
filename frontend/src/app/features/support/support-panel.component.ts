import { Component, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { TideskApiService } from '../../core/services/tidesk-api.service';
import { AuditLogDto, SlaPolicyDto, TicketDto } from '../../core/models/tidesk.models';

@Component({
  selector: 'app-support-panel',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="app-shell">
      <!-- BARRA LATERAL INSTITUCIONAL (#06285C con opción activa #FFD21E y texto #001C45) -->
      <aside class="sidebar">
        <div class="sidebar-brand">
          <svg width="36" height="40" viewBox="0 0 100 116" fill="none">
            <path d="M50 4L92 20V54C92 82.5 73.5 103.5 50 112C26.5 103.5 8 82.5 8 54V20L50 4Z" fill="#001C45" stroke="#FFD21E" stroke-width="5"/>
            <circle cx="50" cy="48" r="16" fill="#FFD21E"/>
            <text x="50" y="53" text-anchor="middle" fill="#001C45" font-weight="900" font-size="13">UNDC</text>
          </svg>
          <div>
            <span class="brand-name">TIDESK</span>
            <span class="brand-tag">{{ isAdmin ? 'Administración General' : 'Panel Jefe de Prácticas' }}</span>
          </div>
        </div>

        <nav class="sidebar-nav">
          <div class="sidebar-group-label">Operación de Soporte</div>
          <button class="nav-item" [class.active]="activeModule === 'dashboard'" (click)="selectModule('dashboard')">
            <span>8.1. Dashboard</span>
          </button>
          <button class="nav-item" [class.active]="activeModule === 'solicitudes'" (click)="selectModule('solicitudes')">
            <span>8.2. Solicitudes</span>
          </button>

          <!-- Módulos exclusivos de Justino (No se muestran a un JP) -->
          <ng-container *ngIf="isAdmin">
            <div class="sidebar-group-label" style="margin-top:14px;">Gestión Institucional</div>
            <button class="nav-item" [class.active]="activeModule === 'usuarios'" (click)="selectModule('usuarios')">
              <span>8.3. Usuarios y JP</span>
            </button>
            <button class="nav-item" [class.active]="activeModule === 'reportes'" (click)="selectModule('reportes')">
              <span>8.4. Reportes</span>
            </button>
            <button class="nav-item" [class.active]="activeModule === 'sla'" (click)="selectModule('sla')">
              <span>8.5. Políticas SLA</span>
            </button>
            <button class="nav-item" [class.active]="activeModule === 'configuracion'" (click)="selectModule('configuracion')">
              <span>8.6. Configuración</span>
            </button>
          </ng-container>

          <div class="sidebar-group-label" style="margin-top:14px;">Cuenta</div>
          <button class="nav-item" [class.active]="activeModule === 'perfil'" (click)="selectModule('perfil')">
            <span>8.7. Mi Perfil</span>
          </button>
        </nav>

        <div class="sidebar-footer">
          <div>Universidad Nacional de Cañete</div>
          <button type="button" class="btn btn-outline" style="width:100%; margin-top:10px;" (click)="onLogout()">Cerrar sesión</button>
        </div>
      </aside>

      <!-- ÁREA PRINCIPAL -->
      <div class="main-workspace">
        <header class="topbar">
          <div class="topbar-left">
            <span class="topbar-uni-badge">UNDC</span>
            <h1 class="topbar-module-title">TIDESK — {{ moduleTitle }}</h1>
          </div>
          <div class="topbar-right">
            <div class="user-pill" *ngIf="user">
              <div class="user-avatar">{{ user.fullName.slice(0, 2).toUpperCase() }}</div>
              <div class="user-meta">
                <span class="user-name">{{ user.fullName }}</span>
                <span class="user-role-tag">{{ isAdmin ? 'Administrador General — Justino' : 'Jefe de Prácticas (JP)' }}</span>
              </div>
            </div>
          </div>
        </header>

        <main class="content-container">
          <div class="welcome-banner">
            <div>
              <h2>{{ isAdmin ? 'Panel de Dirección y Supervisión — Justino' : 'Panel de Tareas Asignadas — Jefe de Prácticas' }}</h2>
              <p>{{ isAdmin ? 'Clasifique solicitudes, asigne Jefes de Prácticas, supervise SLA y ejecute el cierre definitivo con trazabilidad.' : 'Consulte únicamente las solicitudes que Justino le ha asignado, registre avances, evidencias e informe fin de tarea.' }}</p>
            </div>
          </div>

          <!-- 8.1 DASHBOARD -->
          <div *ngIf="activeModule === 'dashboard'">
            <div class="kpi-grid" *ngIf="isAdmin">
              <div class="kpi-card">
                <span class="kpi-label">Total de Tickets</span>
                <span class="kpi-value">{{ tickets.length }}</span>
                <span class="kpi-foot" style="color:#1769E0;">Registrados en plataforma</span>
              </div>
              <div class="kpi-card">
                <span class="kpi-label">Tickets Pendientes</span>
                <span class="kpi-value">{{ countByStatus('PENDIENTE') }}</span>
                <span class="kpi-foot" style="color:#FF9F00;">Por clasificar / asignar</span>
              </div>
              <div class="kpi-card">
                <span class="kpi-label">En Atención / Asignados</span>
                <span class="kpi-value">{{ countByStatus('EN_ATENCION') + countByStatus('ASIGNADO') }}</span>
                <span class="kpi-foot" style="color:#1769E0;">Supervisión activa</span>
              </div>
              <div class="kpi-card">
                <span class="kpi-label">Tickets Cerrados</span>
                <span class="kpi-value">{{ countByStatus('CERRADO') }}</span>
                <span class="kpi-foot" style="color:#009B60;">Cerrados por Justino</span>
              </div>
            </div>
          </div>

          <!-- 8.2 SOLICITUDES -->
          <div *ngIf="activeModule === 'solicitudes' || activeModule === 'dashboard'" class="card-panel">
            <div class="card-panel-header">
              <h3>{{ isAdmin ? 'Listado General de Solicitudes Universitarias' : 'Mis Tareas Asignadas por Justino' }}</h3>
            </div>
            <table class="data-table">
              <thead>
                <tr>
                  <th>Código</th>
                  <th>Título</th>
                  <th>Prioridad</th>
                  <th>Estado</th>
                  <th>Responsable JP</th>
                  <th>Fecha</th>
                </tr>
              </thead>
              <tbody>
                <tr *ngFor="let t of tickets">
                  <td><strong>{{ t.code }}</strong></td>
                  <td>{{ t.title }}</td>
                  <td><span class="badge" [ngClass]="'prio-' + (t.priority?.code || 'media').toLowerCase()">{{ t.priority?.name || 'Media' }}</span></td>
                  <td><span class="badge st-en-atencion">{{ t.status?.name || 'Pendiente' }}</span></td>
                  <td>{{ t.assignedJpName || 'Atención directa Justino' }}</td>
                  <td>{{ t.createdAt | date:'dd/MM/yyyy HH:mm' }}</td>
                </tr>
              </tbody>
            </table>
          </div>

          <!-- 8.5 SLA (Exclusivo de Justino) -->
          <div *ngIf="activeModule === 'sla' && isAdmin" class="card-panel">
            <div class="card-panel-header">
              <h3>Políticas SLA Configurables por Prioridad</h3>
              <span class="badge prio-media">Valores provisionales configurables por Justino</span>
            </div>
            <table class="data-table">
              <thead>
                <tr>
                  <th>Política</th>
                  <th>Tiempo 1ra Respuesta (min)</th>
                  <th>Tiempo Máximo Resolución (min)</th>
                  <th>Alerta Preventiva (%)</th>
                </tr>
              </thead>
              <tbody>
                <tr *ngFor="let p of slaPolicies">
                  <td><strong>{{ p.name }}</strong></td>
                  <td>{{ p.firstResponseTargetMinutes }} min</td>
                  <td>{{ p.resolutionTargetMinutes }} min</td>
                  <td>{{ p.warningThresholdPercent }}%</td>
                </tr>
              </tbody>
            </table>
          </div>

          <!-- 8.6 CONFIGURACIÓN + AUDITORÍA INTERNA (Exclusivo de Justino — Sección 8.6 y 9) -->
          <div *ngIf="activeModule === 'configuracion' && isAdmin" class="card-panel">
            <div class="card-panel-header">
              <h3>Configuración de Catálogos y Bitácora Interna de Auditoría</h3>
            </div>
            <table class="data-table">
              <thead>
                <tr>
                  <th>Fecha y Hora</th>
                  <th>Usuario Responsable</th>
                  <th>Rol</th>
                  <th>Acción</th>
                  <th>Registro Afectado</th>
                  <th>Hash SHA-256</th>
                </tr>
              </thead>
              <tbody>
                <tr *ngFor="let log of auditLogs">
                  <td>{{ log.createdAt | date:'dd/MM/yyyy HH:mm:ss' }}</td>
                  <td>{{ log.userName }}</td>
                  <td>{{ log.userRole }}</td>
                  <td><strong>{{ log.action }}</strong></td>
                  <td>{{ log.affectedRecord }}</td>
                  <td><code>{{ log.entryHash.slice(0, 16) }}...</code></td>
                </tr>
              </tbody>
            </table>
          </div>
        </main>
      </div>
    </div>
  `
})
export class SupportPanelComponent implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly api = inject(TideskApiService);
  private readonly router = inject(Router);

  activeModule: 'dashboard' | 'solicitudes' | 'usuarios' | 'reportes' | 'sla' | 'configuracion' | 'perfil' = 'dashboard';
  tickets: TicketDto[] = [];
  slaPolicies: SlaPolicyDto[] = [];
  auditLogs: AuditLogDto[] = [];

  get user() {
    return this.auth.currentUser;
  }

  get isAdmin(): boolean {
    return this.user?.role === 'admin_general';
  }

  get moduleTitle(): string {
    const map: Record<string, string> = {
      dashboard: 'Dashboard Operativo',
      solicitudes: 'Gestión de Solicitudes',
      usuarios: 'Gestión de Usuarios y Jefes de Prácticas',
      reportes: 'Reportes Estadísticos y Exportación',
      sla: 'Acuerdos de Nivel de Servicio (SLA)',
      configuracion: 'Configuración Institucional y Auditoría Interna',
      perfil: 'Mi Perfil'
    };
    return map[this.activeModule] || 'Panel de Soporte';
  }

  ngOnInit(): void {
    this.api.getTickets().subscribe(rows => (this.tickets = rows));
    if (this.isAdmin) {
      this.api.getSlaPolicies().subscribe(p => (this.slaPolicies = p));
      this.api.getAuditLogs().subscribe(a => (this.auditLogs = a));
    }
  }

  selectModule(mod: 'dashboard' | 'solicitudes' | 'usuarios' | 'reportes' | 'sla' | 'configuracion' | 'perfil'): void {
    if (!this.isAdmin && ['usuarios', 'sla', 'configuracion', 'reportes'].includes(mod)) {
      return;
    }
    this.activeModule = mod;
  }

  countByStatus(code: string): number {
    return this.tickets.filter(t => t.status?.code === code).length;
  }

  onLogout(): void {
    this.auth.logout().subscribe(() => this.router.navigate(['/login']));
  }
}
