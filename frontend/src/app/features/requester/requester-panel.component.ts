import { Component, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { TideskApiService } from '../../core/services/tidesk-api.service';
import { TicketDto } from '../../core/models/tidesk.models';

@Component({
  selector: 'app-requester-panel',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="app-shell">
      <!-- BARRA LATERAL INSTITUCIONAL UNDC (#06285C) -->
      <aside class="sidebar">
        <div class="sidebar-brand">
          <svg width="36" height="40" viewBox="0 0 100 116" fill="none">
            <path d="M50 4L92 20V54C92 82.5 73.5 103.5 50 112C26.5 103.5 8 82.5 8 54V20L50 4Z" fill="#001C45" stroke="#FFD21E" stroke-width="5"/>
            <circle cx="50" cy="48" r="16" fill="#FFD21E"/>
            <text x="50" y="53" text-anchor="middle" fill="#001C45" font-weight="900" font-size="13">UNDC</text>
          </svg>
          <div>
            <span class="brand-name">TIDESK</span>
            <span class="brand-tag">Portal del Solicitante</span>
          </div>
        </div>

        <nav class="sidebar-nav">
          <div class="sidebar-group-label">Atención Universitaria</div>
          <button class="nav-item" [class.active]="activeTab === 'inicio'" (click)="activeTab = 'inicio'">
            <span>Inicio y Resumen</span>
          </button>
          <button class="nav-item" [class.active]="activeTab === 'nueva'" (click)="activeTab = 'nueva'">
            <span>Registrar Solicitud</span>
          </button>
          <button class="nav-item" [class.active]="activeTab === 'mis-solicitudes'" (click)="activeTab = 'mis-solicitudes'">
            <span>Mis Solicitudes</span>
          </button>

          <div class="sidebar-group-label" style="margin-top:14px;">Cuenta Institucional</div>
          <button class="nav-item" [class.active]="activeTab === 'perfil'" (click)="activeTab = 'perfil'">
            <span>Mi Perfil</span>
          </button>
        </nav>

        <div class="sidebar-footer">
          <div>Universidad Nacional de Cañete</div>
          <button type="button" class="btn btn-outline" style="width:100%; margin-top:10px;" (click)="onLogout()">Cerrar sesión</button>
        </div>
      </aside>

      <!-- ÁREA PRINCIPAL (#F4F7FB) -->
      <div class="main-workspace">
        <header class="topbar">
          <div class="topbar-left">
            <span class="topbar-uni-badge">UNDC</span>
            <h1 class="topbar-module-title">Mesa de Ayuda Universitaria — Panel de Solicitantes</h1>
          </div>
          <div class="topbar-right">
            <div class="user-pill" *ngIf="user">
              <div class="user-avatar">{{ user.fullName.slice(0, 2).toUpperCase() }}</div>
              <div class="user-meta">
                <span class="user-name">{{ user.fullName }}</span>
                <span class="user-role-tag">Solicitante Universitario</span>
              </div>
            </div>
          </div>
        </header>

        <main class="content-container">
          <div class="welcome-banner" *ngIf="user">
            <div>
              <h2>Bienvenido(a), {{ user.fullName }}</h2>
              <p>Registre sus solicitudes de soporte y consulte el seguimiento cronológico en tiempo real.</p>
            </div>
            <button class="btn btn-yellow" (click)="activeTab = 'nueva'">+ Nueva Solicitud</button>
          </div>

          <!-- PESTAÑA 1: INICIO Y MIS SOLICITUDES -->
          <div *ngIf="activeTab === 'inicio' || activeTab === 'mis-solicitudes'" class="card-panel">
            <div class="card-panel-header">
              <h3>Mis Solicitudes Registradas</h3>
            </div>
            <table class="data-table">
              <thead>
                <tr>
                  <th>Código Único</th>
                  <th>Título</th>
                  <th>Prioridad</th>
                  <th>Estado</th>
                  <th>Fecha Registro</th>
                  <th>Acción</th>
                </tr>
              </thead>
              <tbody>
                <tr *ngFor="let t of myTickets">
                  <td><strong>{{ t.code }}</strong></td>
                  <td>{{ t.title }}</td>
                  <td><span class="badge" [ngClass]="'prio-' + (t.priority?.code || 'media').toLowerCase()">{{ t.priority?.name || 'Media' }}</span></td>
                  <td><span class="badge st-en-atencion">{{ t.status?.publicLabel || 'Registrado' }}</span></td>
                  <td>{{ t.createdAt | date:'dd/MM/yyyy HH:mm' }}</td>
                  <td><button class="btn btn-outline" (click)="viewTicket(t.id)">Ver seguimiento</button></td>
                </tr>
              </tbody>
            </table>
          </div>

          <!-- PESTAÑA 2: FORMULARIO DE REGISTRO DE SOLICITUDES (Sección 5 — Sin categorías ni servicios de TI) -->
          <div *ngIf="activeTab === 'nueva'" class="card-panel">
            <div class="card-panel-header">
              <h3>Registro de Nueva Solicitud de Soporte</h3>
              <span class="badge st-asignado">Código Único Automático (TID-2026-XXXX)</span>
            </div>

            <form (ngSubmit)="submitNewTicket()">
              <div style="display:grid; grid-template-columns:1fr 1fr; gap:16px;">
                <div class="form-group">
                  <label class="form-label">2. Solicitante (Automático de cuenta autenticada)</label>
                  <input type="text" class="form-control" [value]="user?.fullName" disabled />
                </div>
                <div class="form-group">
                  <label class="form-label">3. Correo institucional verificado (Automático)</label>
                  <input type="text" class="form-control" [value]="user?.email" disabled />
                </div>
              </div>

              <div class="form-group">
                <label class="form-label">4. Título de la solicitud *</label>
                <input type="text" name="title" class="form-control" placeholder="Identifique brevemente el problema o requerimiento" [(ngModel)]="newTitle" required />
              </div>

              <div class="form-group">
                <label class="form-label">5. Descripción detallada *</label>
                <textarea name="desc" rows="4" class="form-control" placeholder="Explique el problema observado o necesidad presentada" [(ngModel)]="newDescription" required></textarea>
              </div>

              <div style="display:grid; grid-template-columns:1fr 1fr; gap:16px;">
                <div class="form-group">
                  <label class="form-label">6. Prioridad *</label>
                  <select name="prio" class="form-control" [(ngModel)]="newPriorityId">
                    <option [ngValue]="1">Baja</option>
                    <option [ngValue]="2">Media</option>
                    <option [ngValue]="3">Alta</option>
                    <option [ngValue]="4">Crítica</option>
                  </select>
                </div>

                <div class="form-group">
                  <label class="form-label">7. Modalidad de Ubicación *</label>
                  <select name="locMode" class="form-control" [(ngModel)]="locationMode">
                    <option value="catalogo">Seleccionar ambiente existente del catálogo</option>
                    <option value="manual">Escribir manualmente dónde ocurre el problema</option>
                  </select>
                </div>
              </div>

              <div class="form-group" *ngIf="locationMode === 'catalogo'">
                <label class="form-label">Ambiente universitario (Aulas, Laboratorios, Oficinas administrativas, Otros)</label>
                <select name="locId" class="form-control" [(ngModel)]="newLocationId">
                  <option *ngFor="let loc of locations" [ngValue]="loc.id">{{ loc.name }} ({{ loc.code }})</option>
                </select>
              </div>

              <div class="form-group" *ngIf="locationMode === 'manual'">
                <label class="form-label">Ubicación escrita manualmente *</label>
                <input type="text" name="customLoc" class="form-control" placeholder="Ej. Pabellón B, segundo piso junto a escalera central" [(ngModel)]="newCustomLocation" />
              </div>

              <div class="form-group">
                <label class="form-label">8. Fotografía (Opcional — Formatos JPG, PNG, WEBP máx. 5 MB)</label>
                <input type="file" class="form-control" accept=".jpg,.jpeg,.png,.webp" (change)="onFileSelected($event)" />
              </div>

              <button type="submit" class="btn btn-primary">Registrar Solicitud en TIDESK</button>
            </form>
          </div>

          <!-- PESTAÑA 3: MI PERFIL -->
          <div *ngIf="activeTab === 'perfil'" class="card-panel">
            <div class="card-panel-header">
              <h3>Mi Perfil Institucional</h3>
            </div>
            <p><strong>Nombre:</strong> {{ user?.fullName }}</p>
            <p><strong>Correo Institucional Verificado (Protegido):</strong> {{ user?.email }}</p>
            <p><strong>Rol:</strong> Solicitante Universitario</p>
          </div>
        </main>
      </div>
    </div>
  `
})
export class RequesterPanelComponent implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly api = inject(TideskApiService);
  private readonly router = inject(Router);

  activeTab: 'inicio' | 'nueva' | 'mis-solicitudes' | 'perfil' = 'inicio';
  myTickets: TicketDto[] = [];
  locations: Array<{ id: number; code: string; name: string }> = [];

  newTitle = '';
  newDescription = '';
  newPriorityId = 2;
  locationMode: 'catalogo' | 'manual' = 'catalogo';
  newLocationId?: number;
  newCustomLocation = '';
  selectedPhoto?: File;

  get user() {
    return this.auth.currentUser;
  }

  ngOnInit(): void {
    this.loadData();
  }

  loadData(): void {
    this.api.getTickets().subscribe(rows => (this.myTickets = rows));
    this.api.getCatalogs().subscribe(cats => {
      this.locations = (cats['locations'] as Array<{ id: number; code: string; name: string }>) || [];
      if (this.locations.length > 0) {
        this.newLocationId = this.locations[0].id;
      }
    });
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    if (input.files && input.files.length > 0) {
      this.selectedPhoto = input.files[0];
    }
  }

  submitNewTicket(): void {
    this.api.createTicket({
      title: this.newTitle,
      description: this.newDescription,
      priorityId: this.newPriorityId,
      locationId: this.locationMode === 'catalogo' ? this.newLocationId : null,
      customLocation: this.locationMode === 'manual' ? this.newCustomLocation : null
    }).subscribe(created => {
      if (this.selectedPhoto) {
        this.api.uploadEvidence(created.id, this.selectedPhoto, 'REGISTRO_SOLICITUD', true).subscribe();
      }
      this.newTitle = '';
      this.newDescription = '';
      this.activeTab = 'mis-solicitudes';
      this.loadData();
    });
  }

  viewTicket(id: number): void {
    this.api.getTicketDetail(id).subscribe();
  }

  onLogout(): void {
    this.auth.logout().subscribe(() => this.router.navigate(['/login']));
  }
}
