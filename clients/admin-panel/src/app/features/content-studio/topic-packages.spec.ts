import { ROLE_TYPES, defaultRole } from './topic-packages.service';

describe('maxöğren topic packages', () => {
  it('gives every content type a default role that accepts it', () => {
    for (const type of ['Video', 'Lesson', 'Audio', 'Document', 'Html5Activity', 'H5P', 'Game', 'AssessmentForm', 'Question']) {
      const role = defaultRole(type);
      expect(role).not.toBeNull();
      expect(ROLE_TYPES[role!]).toContain(type);
    }
    expect(defaultRole('Stimulus')).toBeNull();
  });

  it('lets only tests and questions be a topic test', () => {
    expect(ROLE_TYPES.TopicTest).toEqual(['AssessmentForm', 'Question']);
  });
});
