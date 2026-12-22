# Production rollback — dialysis reader, 21 December 2026

Taken before the deploy that reads every printed blood pressure row from a DaVita Treatment Details Report photo. The image below was the healthy task on ECS before `:latest` moved. Restoring it brings back the earlier reader, which kept only a couple of readings from those photos.

| | |
| --- | --- |
| Date | 2026-12-21 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/2e614057b3a64c86ae213e1a13f51fa1` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261221-pre-dialysis-reader` |
| Image digest | `sha256:464670f512694f44cf048cca9fc088fd2577038ecc27215b1a8d2bfd25c419d0` |
| linux/amd64 manifest | `sha256:059b988fcd5cd8a2de7630ac66a0ac71c4b8ca3f0caa6a677ec413b53135126e` |
| Git branch | `registration-update-video-instruction-added` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261221-pre-dialysis-reader"

& $aws cloudformation deploy `
  --region us-east-1 `
  --stack-name medicalmanager `
  --template-file aws\cloudformation.yml `
  --capabilities CAPABILITY_NAMED_IAM `
  --parameter-overrides "ImageUri=$image"

& $aws ecs update-service `
  --region us-east-1 `
  --cluster medicalmanager `
  --service medicalmanager-app `
  --force-new-deployment
```

Wait until the service rollout is `COMPLETED` and the running task reports `HEALTHY`.
