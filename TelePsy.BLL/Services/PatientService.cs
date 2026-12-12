using System;
using System.Linq;
using System.Threading.Tasks;
using TelePsy.BLL.Interfaces;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;

namespace TelePsy.BLL.Services
{
    public class PatientService : IPatientService
    {
        private readonly IUnitOfWork _unitOfWork;

        public PatientService(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task<PatientProfileDto> GetProfileAsync(string userId)
        {
            var person = (await _unitOfWork.Repository<Person>().GetAsync(p => p.UserId == userId)).FirstOrDefault();
            if (person == null)
            {
                return new PatientProfileDto();
            }

            var patient = (await _unitOfWork.Repository<Patient>().GetAsync(p => p.PersonId == person.Id)).FirstOrDefault();

            return new PatientProfileDto
            {
                FirstName = person.FirstName,
                LastName = person.LastName,
                DateOfBirth = person.DateOfBirth.Year > 1900 ? person.DateOfBirth : null,
                Gender = string.Equals(person.Gender, "No especificado", StringComparison.OrdinalIgnoreCase) ? null : person.Gender,
                DocumentType = person.DocumentType,
                DocumentNumber = person.DocumentNumber,
                City = string.Equals(person.City, "Sin ciudad", StringComparison.OrdinalIgnoreCase) ? null : person.City,
                State = string.Equals(person.State, "Sin departamento", StringComparison.OrdinalIgnoreCase) ? null : person.State,
                Hobbies = patient?.Interests
            };
        }

        public async Task UpdateProfileAsync(string userId, PatientProfileDto dto)
        {
            var person = (await _unitOfWork.Repository<Person>().GetAsync(p => p.UserId == userId)).FirstOrDefault();
            
            if (person == null)
            {
                throw new Exception("Patient not found.");
            }

            if (!string.IsNullOrWhiteSpace(dto.FirstName))
            {
                person.FirstName = dto.FirstName.Trim();
            }
            if (dto.LastName != null)
            {
                person.LastName = dto.LastName.Trim();
            }
            if (dto.DateOfBirth.HasValue) 
            {
                person.DateOfBirth = dto.DateOfBirth.Value;
            }
            person.Gender = string.IsNullOrWhiteSpace(dto.Gender) ? person.Gender : dto.Gender.Trim();
            person.DocumentType = string.IsNullOrWhiteSpace(dto.DocumentType) ? person.DocumentType : dto.DocumentType.Trim();
            person.DocumentNumber = string.IsNullOrWhiteSpace(dto.DocumentNumber) ? person.DocumentNumber : dto.DocumentNumber.Trim();
            if (!string.IsNullOrWhiteSpace(dto.City))
            {
                person.City = dto.City.Trim();
            }
            if (!string.IsNullOrWhiteSpace(dto.State))
            {
                person.State = dto.State.Trim();
            }

            _unitOfWork.Repository<Person>().Update(person);

            var patient = (await _unitOfWork.Repository<Patient>().GetAsync(p => p.PersonId == person.Id)).FirstOrDefault();
            if (patient != null && dto.Hobbies != null)
            {
                patient.Interests = dto.Hobbies;
                _unitOfWork.Repository<Patient>().Update(patient);
            }

            await _unitOfWork.CompleteAsync();
        }

        public async Task<PatientDetailDto?> GetPatientByIdAsync(int id)
        {
            var patient = (await _unitOfWork.Repository<Patient>().GetAsync(
                p => p.Id == id,
                includeProperties: "Person,Person.User"
            )).FirstOrDefault();

            if (patient == null) return null;

            var fullName = patient.Person != null 
                ? $"{patient.Person.FirstName} {patient.Person.LastName}".Trim() 
                : $"Paciente #{patient.Id}";

            return new PatientDetailDto
            {
                Id = patient.Id,
                FullName = fullName,
                FirstName = patient.Person?.FirstName ?? "",
                LastName = patient.Person?.LastName ?? "",
                Email = patient.Person?.User?.Email,
                Phone = patient.Person?.PhoneNumber,
                DateOfBirth = patient.Person?.DateOfBirth,
                Gender = patient.Person?.Gender,
                DocumentType = patient.Person?.DocumentType,
                DocumentNumber = patient.Person?.DocumentNumber,
                Address = patient.Person?.Address,
                City = patient.Person?.City,
                Occupation = patient.Occupation,
                EmergencyContact = patient.EmergencyContact
            };
        }
    }
}
