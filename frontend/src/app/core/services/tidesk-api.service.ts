import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { AuditLogDto, SlaPolicyDto, TicketDto } from '../models/tidesk.models';

@Injectable({ providedIn: 'root' })
export class TideskApiService {
  private readonly http = inject(HttpClient);

  getDashboardStats(): Observable<Record<string, unknown>> {
    return this.http.get<Record<string, unknown>>('/api/dashboard/stats');
  }

  getTickets(filters: Record<string, string | number | undefined> = {}): Observable<TicketDto[]> {
    let params = new HttpParams();
    Object.entries(filters).forEach(([k, v]) => {
      if (v !== undefined && v !== '') {
        params = params.set(k, String(v));
      }
    });
    return this.http.get<TicketDto[]>('/api/tickets', { params });
  }

  getTicketDetail(id: number): Observable<Record<string, unknown>> {
    return this.http.get<Record<string, unknown>>(`/api/tickets/${id}`);
  }

  createTicket(payload: Record<string, unknown>): Observable<TicketDto> {
    return this.http.post<TicketDto>('/api/tickets', payload);
  }

  classifyTicket(id: number, payload: Record<string, unknown>): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`/api/tickets/${id}/classify`, payload);
  }

  changePriority(id: number, priorityId: number, reason: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`/api/tickets/${id}/priority`, { priorityId, reason });
  }

  assignJp(id: number, jpUserId: string, taskInstructions: string, reassignmentReason?: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`/api/tickets/${id}/assign-jp`, {
      jpUserId,
      taskInstructions,
      reassignmentReason
    });
  }

  registerProgress(id: number, entryType: string, content: string, isVisibleToRequester = true): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`/api/tickets/${id}/progress`, {
      entryType,
      content,
      isVisibleToRequester
    });
  }

  completeJpTask(id: number, completionSummary: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`/api/tickets/${id}/complete-jp`, { completionSummary });
  }

  verifyJpTask(id: number, decision: 'APROBAR' | 'DEVOLVER', verificationNotes: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`/api/tickets/${id}/verify-jp`, { decision, verificationNotes });
  }

  registerDiagnostic(id: number, rootCause: string, technicalFindings: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`/api/tickets/${id}/diagnostic`, { rootCause, technicalFindings });
  }

  registerSolution(
    id: number,
    solutionSummary: string,
    solutionDetails: string,
    preventiveRecommendations?: string,
    closeImmediately = false
  ): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`/api/tickets/${id}/solution`, {
      solutionSummary,
      solutionDetails,
      preventiveRecommendations,
      closeImmediately
    });
  }

  closeTicket(id: number, closingRemarks: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`/api/tickets/${id}/close`, { closingRemarks });
  }

  uploadEvidence(ticketId: number, file: File, stage = 'AVANCE_JP', isVisibleToRequester = true): Observable<unknown> {
    const formData = new FormData();
    formData.append('file', file);
    formData.append('stage', stage);
    formData.append('isVisibleToRequester', String(isVisibleToRequester));
    return this.http.post(`/api/evidences/ticket/${ticketId}`, formData);
  }

  getUsers(q?: string): Observable<Record<string, unknown>[]> {
    const params = q ? new HttpParams().set('q', q) : undefined;
    return this.http.get<Record<string, unknown>[]>('/api/users', { params });
  }

  createJp(payload: Record<string, unknown>): Observable<{ message: string; id: string }> {
    return this.http.post<{ message: string; id: string }>('/api/users/jp', payload);
  }

  toggleUserActive(id: string): Observable<{ message: string; isActive: boolean }> {
    return this.http.put<{ message: string; isActive: boolean }>(`/api/users/${id}/toggle-active`, {});
  }

  updateJpPermissions(id: string, grantedPermissionCodes: string[], reason: string): Observable<{ message: string }> {
    return this.http.put<{ message: string }>(`/api/users/${id}/jp-permissions`, {
      grantedPermissionCodes,
      reason
    });
  }

  getSlaPolicies(): Observable<SlaPolicyDto[]> {
    return this.http.get<SlaPolicyDto[]>('/api/sla');
  }

  updateSlaPolicy(id: number, payload: Record<string, number>): Observable<{ message: string }> {
    return this.http.put<{ message: string }>(`/api/sla/${id}`, payload);
  }

  getCatalogs(): Observable<Record<string, unknown[]>> {
    return this.http.get<Record<string, unknown[]>>('/api/catalogs');
  }

  deleteCatalogItemConfirmed(catalogType: string, itemId: number, adminPassword: string, reason: string): Observable<{ mode: string; message: string }> {
    return this.http.post<{ mode: string; message: string }>('/api/catalogs/delete-confirmed', {
      catalogType,
      itemId,
      adminPassword,
      reason
    });
  }

  getAuditLogs(record?: string): Observable<AuditLogDto[]> {
    const params = record ? new HttpParams().set('record', record) : undefined;
    return this.http.get<AuditLogDto[]>('/api/audit', { params });
  }
}
