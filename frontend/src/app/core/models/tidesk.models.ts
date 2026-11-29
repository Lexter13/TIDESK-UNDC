export type TideskRole = 'solicitante' | 'admin_general' | 'jefe_practicas';

export interface AuthUserSession {
  id: string;
  fullName: string;
  email: string;
  role: TideskRole;
  panel: 'solicitante' | 'soporte';
  department: string;
  phoneNumber?: string;
  permissions: string[];
}

export interface PriorityDto {
  id: number;
  code: 'BAJA' | 'MEDIA' | 'ALTA' | 'CRITICA';
  name: string;
  level: number;
  colorHex: string;
}

export interface TicketStatusDto {
  id: number;
  code: 'PENDIENTE' | 'ASIGNADO' | 'EN_ATENCION' | 'TRABAJO_JP_TERMINADO' | 'RESUELTO' | 'CERRADO';
  name: string;
  publicLabel: string;
  isTerminal: boolean;
}

export interface TicketDto {
  id: number;
  code: string;
  requesterId: string;
  requesterEmail: string;
  requesterName?: string;
  title: string;
  description: string;
  priorityId: number;
  priority?: PriorityDto;
  statusId: number;
  status?: TicketStatusDto;
  campusId?: number;
  locationId?: number;
  customLocation?: string;
  itAreaId?: number;
  categoryId?: number;
  subcategoryId?: number;
  itServiceId?: number;
  assignedJpId?: string;
  assignedJpName?: string;
  createdAt: string;
  updatedAt: string;
  resolvedAt?: string;
  closedAt?: string;
}

export interface SlaPolicyDto {
  id: number;
  priorityId: number;
  name: string;
  firstResponseTargetMinutes: number;
  resolutionTargetMinutes: number;
  warningThresholdPercent: number;
  isProvisionalConfigurable: boolean;
}

export interface AuditLogDto {
  id: number;
  userId?: string;
  userName: string;
  userRole: string;
  action: string;
  affectedRecord: string;
  oldValues?: string;
  newValues?: string;
  ipAddress?: string;
  entryHash: string;
  createdAt: string;
}
