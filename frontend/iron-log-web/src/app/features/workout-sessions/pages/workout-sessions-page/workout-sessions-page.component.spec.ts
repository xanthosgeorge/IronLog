import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, Subject } from 'rxjs';
import { WorkoutSessionsPageComponent } from './workout-sessions-page.component';
import { WorkoutSessionService } from '../../services/workout-session.service';
import { ExerciseService } from '../../../exercises/services/exercise.service';
import { WorkoutSession } from '../../models/workout-session.model';

describe('WorkoutSessionsPageComponent', () => {
  let fixture: ComponentFixture<WorkoutSessionsPageComponent>;
  let component: WorkoutSessionsPageComponent;
  let service: jasmine.SpyObj<WorkoutSessionService>;
  let response: Subject<{ id: string }>;
  const session: WorkoutSession = {
    id: 'session', title: 'Upper A', sessionDate: '2026-10-05T14:00:00Z', totalVolume: 1440,
    exercises: [{ id: 'item', exerciseId: 'bench', exerciseName: 'Bench Press', orderIndex: 1,
      sets: [{ id: 'set', setNumber: 1, weight: 60, reps: 8, isWarmup: false }] }]
  };

  beforeEach(async () => {
    service = jasmine.createSpyObj('WorkoutSessionService', ['getRecent', 'getById', 'create', 'update']);
    response = new Subject();
    service.getRecent.and.returnValue(of({ items: [session], total: 1, hasMore: false }));
    service.getById.and.returnValue(of(session));
    service.create.and.returnValue(response);
    service.update.and.returnValue(of(undefined));
    await TestBed.configureTestingModule({
      imports: [WorkoutSessionsPageComponent],
      providers: [
        { provide: WorkoutSessionService, useValue: service },
        { provide: ExerciseService, useValue: { getAll: () => of([
          { id: 'bench', name: 'Bench Press', muscleGroupId: 'chest', muscleGroupName: 'Chest', isActive: true },
          { id: 'hip', name: 'Hip Thrust', muscleGroupId: 'glutes', muscleGroupName: 'Glutes', isActive: true }
        ]) } }
      ]
    }).compileComponents();
    fixture = TestBed.createComponent(WorkoutSessionsPageComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });
  afterEach(() => fixture.destroy());

  it('prefills an existing workout and sends changes through update while preserving its timestamp', () => {
    component.edit(session);
    expect(component.dialog.nativeElement.open).toBeTrue();
    expect(component.form.title).toBe(session.title);
    expect(component.form.exercises[0].sets[0].weight).toBe(60);
    component.form.exercises[0].sets[0].weight = 75;
    component.form.title = 'Updated workout';
    component.save();
    expect(service.create).not.toHaveBeenCalled();
    expect(service.update).toHaveBeenCalledWith(session.id, jasmine.objectContaining({
      title: 'Updated workout', sessionDate: session.sessionDate
    }));
    expect(service.update.calls.mostRecent().args[1].exercises[0].sets[0].weight).toBe(75);
    expect(session.exercises[0].sets[0].weight).toBe(60);
  });

  it('resets edits to the loaded workout and keeps them visible after an update failure', () => {
    const pending = new Subject<void>();
    service.update.and.returnValue(pending);
    component.edit(session);
    component.form.title = 'Changed';
    component.resetForm();
    expect(component.form.title).toBe(session.title);
    component.form.exercises[0].sets[0].weight = 80;
    component.save();
    pending.error(new Error('offline'));
    expect(component.dialog.nativeElement.open).toBeTrue();
    expect(component.form.exercises[0].sets[0].weight).toBe(80);
    expect(component.isSaving).toBeFalse();
  });

  it('places Add Exercise directly before Save in the footer', () => {
    const footer = fixture.nativeElement.querySelector('.session-form > .form-actions') as HTMLElement;
    const buttons = Array.from(footer.querySelectorAll('button'));
    expect(buttons[buttons.length - 2].textContent).toContain('Add Exercise');
    expect(buttons[buttons.length - 1].textContent).toContain('Save');
    expect(fixture.nativeElement.querySelector('.exercise-title button')).toBeNull();
  });

  it('filters exercise options per row and clears a selection outside the selected group', () => {
    component.exercises = [
      { id: 'bench', name: 'Bench Press', muscleGroupId: 'chest', muscleGroupName: 'Chest', isActive: true },
      { id: 'hip', name: 'Hip Thrust', muscleGroupId: 'glutes', muscleGroupName: 'Glutes', isActive: true }
    ];
    component.openCreateDialog();
    component.addExercise();
    const first = component.form.exercises[0];
    const second = component.form.exercises[1];
    first.sets[0].reps = 12;
    first.muscleGroupId = 'glutes';
    component.onMuscleGroupChange(first);
    fixture.detectChanges();
    expect(first.exerciseId).toBe('');
    expect(first.sets[0].reps).toBe(12);
    const exerciseSelect = (fixture.nativeElement.querySelector('.exercise-card') as HTMLElement)
      .querySelectorAll('select')[1];
    expect(Array.from(exerciseSelect.options).map(option => option.value)).toEqual(['', 'hip']);
    expect(component.exercisesFor(second).length).toBe(2);
    first.exerciseId = 'hip';
    first.muscleGroupId = '';
    component.onMuscleGroupChange(first);
    expect(first.exerciseId).toBe('hip');
    expect(component.exercisesFor(first).length).toBe(2);
    component.resetForm();
    expect(component.form.exercises[0].muscleGroupId).toBe('');
  });

  it('shows ten sessions and appends the next page until there are no more', () => {
    const items = Array.from({ length: 10 }, (_, i) => ({ ...session, id: `session-${i}` }));
    service.getRecent.and.returnValue(of({ items, total: 11, hasMore: true }));
    component.loadPageData();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('.data-table tbody tr').length).toBe(10);
    service.getRecent.and.returnValue(of({ items: [{ ...session, id: 'last' }], total: 11, hasMore: false }));
    component.loadMore();
    fixture.detectChanges();
    expect(service.getRecent).toHaveBeenCalledWith(10);
    expect(component.sessions.length).toBe(11);
    expect(component.sessions[0].id).toBe('session-0');
    expect(component.hasMore).toBeFalse();
  });

  it('prevents repeated requests and preserves rows on a load-more error', () => {
    component.hasMore = true;
    const more = new Subject<{ items: WorkoutSession[]; total: number; hasMore: boolean }>();
    service.getRecent.and.returnValue(more);
    component.loadMore();
    component.loadMore();
    expect(service.getRecent).toHaveBeenCalledTimes(2);
    more.error(new Error('offline'));
    expect(component.sessions).toEqual([session]);
    expect(component.isLoadingMore).toBeFalse();
    expect(component.hasMore).toBeTrue();
  });

  it('shows workouts in a table and opens the form only on demand', () => {
    expect(fixture.nativeElement.querySelectorAll('.data-table tbody tr').length).toBe(1);
    expect(component.dialog.nativeElement.open).toBeFalse();
    (fixture.nativeElement.querySelector('.page-header button') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(component.dialog.nativeElement.open).toBeTrue();
    expect(document.activeElement).toBe(component.dialog.nativeElement.querySelector('input[name="title"]'));
  });

  it('preserves multiple exercises and sets in the payload and closes after saving', () => {
    component.openCreateDialog();
    const first = component.form.exercises[0];
    first.sets[0].weight = 60;
    first.sets[0].reps = 8;
    component.addSet(first);
    first.sets[1].weight = 20;
    first.sets[1].reps = 12;
    first.sets[1].isWarmup = true;
    component.addExercise();
    component.form.exercises[1].sets[0].reps = 10;
    component.save();
    component.save();
    expect(service.create).toHaveBeenCalledTimes(1);
    const payload = service.create.calls.mostRecent().args[0];
    expect(payload.exercises.length).toBe(2);
    expect(payload.exercises[0].sets.map(set => set.setNumber)).toEqual([1, 2]);
    expect(payload.exercises[0].sets[1].isWarmup).toBeTrue();
    expect(payload.exercises[1].orderIndex).toBe(2);
    expect(component.dialog.nativeElement.open).toBeTrue();
    response.next({ id: 'new' });
    expect(component.dialog.nativeElement.open).toBeFalse();
    expect(service.getRecent).toHaveBeenCalledTimes(2);
    expect(component.successMessage).toBeTruthy();
  });

  it('retains the workout form when the API rejects a save', () => {
    component.openCreateDialog();
    component.form.title = 'Unsaved workout';
    component.form.exercises[0].sets[0].reps = 8;
    component.save();
    response.error(new Error('offline'));
    expect(component.dialog.nativeElement.open).toBeTrue();
    expect(component.form.title).toBe('Unsaved workout');
    expect(component.isSaving).toBeFalse();
    expect(component.errorMessage).toBeTruthy();
  });

  it('validates sets before submitting and blocks dismissal during a pending save', () => {
    component.openCreateDialog();
    component.save();
    expect(service.create).not.toHaveBeenCalled();
    component.form.exercises[0].sets[0].reps = 8;
    component.save();
    fixture.detectChanges();
    component.closeDialog();
    const cancel = new Event('cancel', { cancelable: true });
    component.dialog.nativeElement.dispatchEvent(cancel);
    expect(cancel.defaultPrevented).toBeTrue();
    expect(component.dialog.nativeElement.open).toBeTrue();
    expect((component.dialog.nativeElement.querySelector('fieldset') as HTMLFieldSetElement).disabled).toBeTrue();
  });

  it('allows cancellation and starts with a fresh form next time', () => {
    component.openCreateDialog();
    component.form.title = 'Discarded';
    component.addExercise();
    component.closeDialog();
    expect(component.dialog.nativeElement.open).toBeFalse();
    component.openCreateDialog();
    expect(component.form.title).toBe('Upper A');
    expect(component.form.exercises.length).toBe(1);
  });

  it('opens workout details independently of the registration form', () => {
    component.viewDetails(session);
    fixture.detectChanges();
    expect(service.getById).toHaveBeenCalledWith(session.id);
    expect(component.detailsDialog.nativeElement.open).toBeTrue();
    expect(component.dialog.nativeElement.open).toBeFalse();
    expect(component.detailsDialog.nativeElement.textContent).toContain('Bench Press');
  });
});
